using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using SimpleJSON;
using XUnity.AutoTranslator.Plugin.Core.Configuration;
using XUnity.AutoTranslator.Plugin.Core.Web;
using XUnity.Common.Logging;

namespace XUnity.AutoTranslator.Plugin.Core.Endpoints
{
   internal sealed partial class AIsuEndpoint
   {
      private IInitializationContext _settings;
      private bool _watchFile;
      private readonly string _session = Guid.NewGuid().ToString( "N" );
      private readonly Stopwatch _clock = Stopwatch.StartNew();
      private long _next;
      private string _ack = "", _error = "";
      private XUnityWebResponse _reply;
      private readonly Dictionary<string, UntranslatedText> _originals = new Dictionary<string, UntranslatedText>();

      internal void Remember( string wireText, UntranslatedText key )
      {
         // Recover XUnity's whitespace and templated arguments when replaying an edit.
         _originals[wireText] = key;
      }

      internal int Requests, Sent, Hits, Skipped, Waiting;
      private readonly Queue<JSONObject> _events = new Queue<JSONObject>();
      private int _inFlight;
      private long _sequence;
      internal int Pending => _events.Count;
      internal void Observe( object ui, string text, string translated )
      {
         if( string.IsNullOrEmpty( text ) || text.Length > Settings.MaxCharactersPerTranslation || text.Trim().Length == 0 || translated == text ) return;
         var origin = Capture( ui );
         var row = new JSONObject();
         row["text"] = text;
         row["seq"] = (++_sequence).ToString();
         if( translated != null ) { row["cached"] = translated; Hits++; }
         else Skipped++;
         if( _metadata ) { row["path"] = origin.Path; row["component"] = origin.Component; row["scene"] = origin.Scene; }
         if( _events.Count >= 4096 ) return;
         _events.Enqueue( row );
         if( _reply == null ) _next = 0;
      }

      private JSONObject Snapshot()
      {
         var s = new JSONObject();
         s["DelayMs"] = DelayMs;
         s["TypingDelayMs"] = TypingDelayMs;
         s["MaxWaitMs"] = MaxWaitMs;
         s["Concurrency"] = _concurrency;
         s["BatchSize"] = _batch;
         s["FastPaths"] = string.Join( "|", _fastPaths );
         s["TypingPaths"] = string.Join( "|", _typingPaths );
         s["SendMetadata"] = _metadata;
         s["WatchFile"] = _watchFile;
         s["EnableBatching"] = Settings.EnableBatching;
         s["MaxCharactersPerTranslation"] = Settings.MaxCharactersPerTranslation;
         s["MinDialogueChars"] = Settings.MinDialogueChars;
         s["IgnoreWhitespaceInDialogue"] = Settings.IgnoreWhitespaceInDialogue;
         return s;
      }

      private void Configure( JSONNode s )
      {
         if( !s.IsObject || s.Count != Snapshot().Count ) throw new FormatException( "Invalid settings" );
         int Number( string key, int low, int high )
         {
            var n = s[key];
            if( !n.IsNumber || n.AsInt < low || n.AsInt > high ) throw new FormatException( key );
            return n.AsInt;
         }
         foreach( var k in new[] { "FastPaths", "TypingPaths" } )
         {
            var field = s[k];
            if( !field.IsString || field.Value.Length > 1024 || field.Value.IndexOfAny( new[]{ '\n', '\r', '\0' } ) >= 0 )
               throw new FormatException( k );
         }
         foreach( var k in new[] { "EnableBatching", "IgnoreWhitespaceInDialogue", "SendMetadata", "WatchFile" } )
            if( !s[k].IsBoolean ) throw new FormatException( k );
         var delay = Number( "DelayMs", 0, 5000 );
         var typing = Number( "TypingDelayMs", 0, 5000 );
         var wait = Number( "MaxWaitMs", Math.Max( 100, Math.Max( delay, typing ) ), 120000 );
         var concurrency = Number( "Concurrency", 1, 16 );
         var batch = Number( "BatchSize", 1, 64 );
         var limit = Number( "MaxCharactersPerTranslation", 1, 2500 );
         var min = Number( "MinDialogueChars", 0, 2500 );
         _settings.SetSetting( Id, "DelayMs", DelayMs = delay );
         _settings.SetSetting( Id, "TypingDelayMs", TypingDelayMs = typing );
         _settings.SetSetting( Id, "MaxWaitMs", MaxWaitMs = wait );
         _settings.SetSetting( Id, "Concurrency", _concurrency = concurrency );
         _settings.SetSetting( Id, "BatchSize", _batch = batch );
         _settings.SetSetting( Id, "SendMetadata", _metadata = s["SendMetadata"].AsBool );
         _settings.SetSetting( Id, "WatchFile", _watchFile = s["WatchFile"].AsBool );
         _settings.SetSetting( Id, "FastPaths", s["FastPaths"].Value );
         _settings.SetSetting( Id, "TypingPaths", s["TypingPaths"].Value );
         _fastPaths = s["FastPaths"].Value.Split( '|' );
         _typingPaths = s["TypingPaths"].Value.Split( '|' );
         _settings.SetSetting( "Behaviour", "EnableBatching", Settings.EnableBatching = s["EnableBatching"].AsBool );
         _settings.SetSetting( "Behaviour", "MaxCharactersPerTranslation", Settings.MaxCharactersPerTranslation = limit );
         _settings.SetSetting( "Behaviour", "MinDialogueChars", Settings.MinDialogueChars = min );
         _settings.SetSetting( "Behaviour", "IgnoreWhitespaceInDialogue", Settings.IgnoreWhitespaceInDialogue = s["IgnoreWhitespaceInDialogue"].AsBool );
         PluginEnvironment.Current.SaveConfig();
      }

      // Rule output is a session overlay. Keep the user's file and the normal
      // cache intact so toggling a rule can restore the previous translation.
      internal readonly Dictionary<string,string> RuleValues = new Dictionary<string,string>();
      private readonly List<string> _probes = new List<string>();
      private string _ruleRevision = "";

      private void SyncRules( AutoTranslationPlugin plugin, JSONNode command )
      {
         if( command["anchors"].IsArray )
         {
            _ruleRevision = command["ruleRevision"].Value;
            _probes.Clear();
            _probes.AddRange( RuleValues.Keys );
            var anchors = command["anchors"];
            if( anchors.Count == 0 ) return;
            foreach( var source in plugin.TextCache.AIsuEntries.Keys )
            {
               if( RuleValues.ContainsKey( source ) || source.Length > 65536 ) continue;
               for( int i = 0; i < anchors.Count; i++ )
               {
                  if( !source.Contains( anchors[i].Value ) ) continue;
                  _probes.Add( source );
                  break;
               }
            }
            return;
         }
         var values = command["values"];
         if( !values.IsArray || values.Count != Math.Min( 128, _probes.Count ) ) return;
         var edits = new Dictionary<string,string>();
         for( int i = 0; i < values.Count; i++ )
         {
            var source = _probes[i];
            var value = values[i].Value;
            if( !string.IsNullOrEmpty( value ) )
            {
               var key = plugin.GetCacheKey( source, false );
               edits[source] = RuleValues[source] = plugin.TranslationManager.CurrentEndpoint.PostProcessTranslation( key, value, true );
            }
            else if( RuleValues.Remove( source ) )
            {
               edits[source] = plugin.TextCache.AIsuEntries.TryGetValue( source, out var old ) ? old : source;
            }
         }
         _probes.RemoveRange( 0, values.Count );
         if( edits.Count > 0 ) plugin.RefreshAIsu( edits );
      }

      private JSONObject PollBody()
      {
         var body = new JSONObject();
         body["session"] = _session;
         AddIdentity( body );
         body["from"] = _settings.SourceLanguage;
         body["to"] = _settings.DestinationLanguage;
         body["settings"] = Snapshot();
         body["ruleRevision"] = _ruleRevision;
         if( _probes.Count > 0 )
         {
            var probes = new JSONArray();
            for( int i = 0; i < Math.Min( 128, _probes.Count ); i++ ) probes.Add( _probes[i].Trim() );
            body["probes"] = probes;
         }
         var events = new JSONArray();
         foreach( var row in _events ){
            row["id"] = events.Count; events.Add( row );
            if( events.Count == 64 ) break;
         }
         _inFlight = events.Count;
         if( _inFlight > 0 ) body["events"] = events;
         body["ack"] = _ack;
         body["error"] = _error;
         return body;
      }

      private void Receive( AutoTranslationPlugin plugin, JSONNode command )
      {
         if( command == null || !command.IsObject ) return;
         if( command["ruleRevision"].IsString ) { SyncRules( plugin, command ); return; }
         if( !command["id"].IsString ) return;
         var id = command["id"].Value;
         if( id == _ack ) return;
         _ack = id;
         _error = "";
         try
         {
            if( command["settings"].IsObject ) Configure( command["settings"] );
            else
            {
               var src = command["src"].Value;
               var dst = command["dst"].Value;
               if( string.IsNullOrEmpty( src ) || string.IsNullOrEmpty( dst ) || dst.Trim().Length == 0 )
                  throw new FormatException( "Invalid translation" );
               _originals.TryGetValue( src, out var key );
               plugin.ApplyAIsu( src, dst, key );
            }
         }
         catch( Exception e )
         {
            _error = e.Message;
            XuaLogger.AutoTranslator.Warn( e, "Could not apply AIsu update." );
         }
      }

      // Poll asynchronously. Only the Unity update loop touches components or preferences.
      public void Update()
      {
         var plugin = AutoTranslationPlugin.Current;
         if( plugin?.TranslationManager?.CurrentEndpoint?.Endpoint != this ) return;
         try { plugin.TextCache?.UpdateAIsuWatcher( plugin, _watchFile ); }
         catch( Exception e )
         {
            _watchFile = false;
            XuaLogger.AutoTranslator.Warn( e, "AIsu file monitoring stopped. Check the configured output path." );
         }
         if( _reply != null )
         {
            if( _reply.keepWaiting ) return;
            var result = _reply;
            _reply = null;
            _next = _clock.ElapsedMilliseconds + 1000;
            if( result.Error != null || result.Code != HttpStatusCode.OK ) return;
            var command = JSON.Parse( result.Data );
            while( _inFlight > 0 ){ _events.Dequeue(); _inFlight--; }
            if( _events.Count > 0 ) _next = 0;
            Receive( plugin, command );
            if( command != null && command.Count > 0 ) _next = _clock.ElapsedMilliseconds + 50;
         }
         if( _clock.ElapsedMilliseconds < _next ) return;
         _next = _clock.ElapsedMilliseconds + 2000;
         var request = new XUnityWebRequest( "POST", new Uri( new Uri( _url ), "/api/poll" ).AbsoluteUri, PollBody().ToString() );
         request.Headers[HttpRequestHeader.ContentType] = "application/json; charset=utf-8";
         request.Headers["X-AIsu"] = "1";
         _reply = new XUnityWebClient().Send( request );
      }
   }
}
