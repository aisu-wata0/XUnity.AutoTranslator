using System;
using System.Diagnostics;
using System.Net;
using SimpleJSON;
using XUnity.AutoTranslator.Plugin.Core.Configuration;
using XUnity.AutoTranslator.Plugin.Core.Endpoints.Http;
using XUnity.AutoTranslator.Plugin.Core.Extensions;
using XUnity.AutoTranslator.Plugin.Core.Web;
using XUnity.AutoTranslator.Plugin.Utilities;

namespace XUnity.AutoTranslator.Plugin.Core.Endpoints
{
   // Built into the fork so component data never has to be correlated by text.
   internal sealed partial class AIsuEndpoint : HttpEndpoint, IMonoBehaviour_Update
   {
      public override string Id => "AIsu";
      public override string FriendlyName => "AIsu (local)";
      public override int MaxConcurrency => _concurrency;
      public override int MaxTranslationsPerRequest => _batch;
      private int _concurrency = 1, _batch = 1;
      private string _url, _profile;
      private bool _metadata;
      private JSONObject _identity;

      // Read once on the Unity thread. Older Unity versions omit several properties.
      private static JSONObject GameIdentity()
      {
         var result = new JSONObject();
         try { result["executable"] = Process.GetCurrentProcess().MainModule.FileName; }
         catch( Exception )
         {
            try { result["executable"] = ApplicationInformation.StartupPath; }
            catch( Exception ) { /* Retain the legacy game field. */ }
         }
         Type app;
         try
         {
            app = Type.GetType( "UnityEngine.Application, UnityEngine.CoreModule", false )
               ?? Type.GetType( "UnityEngine.Application, UnityEngine", false );
         }
         catch( Exception ) { return result; }
         if( app == null ) return result;
         foreach( var key in new[] { "productName", "companyName", "identifier", "version" } )
         {
            try
            {
               var value = app.GetProperty( key )?.GetValue( null, null ) as string;
               if( !string.IsNullOrEmpty( value ) ) result[key.Replace( "Name", "" )] = value;
            }
            catch( Exception ) { /* Optional Unity metadata. */ }
         }
         return result;
      }

      private void AddIdentity( JSONObject body )
      {
         body["game"] = Settings.ApplicationName ?? "";
         body["profile"] = _profile;
         if( _metadata && !string.IsNullOrEmpty( Settings.ApplicationName ) )
            foreach( var pair in _identity ) body[pair.Key] = pair.Value;
      }
      private string[] _fastPaths, _typingPaths;
      internal int DelayMs, TypingDelayMs, MaxWaitMs;

      public override void Initialize( IInitializationContext context )
      {
         int Read( string key, int initial, int min, int max )
         {
            var value = context.GetOrCreateSetting( Id, key, initial );
            return Math.Max( min, Math.Min( max, value ) );
         }
         _settings = context;
         _identity = GameIdentity();
         _watchFile = context.GetOrCreateSetting( Id, "WatchFile", true );
         _url = "http://127.0.0.1:" + Read( "Port", 5724, 1, 65535 ) + "/api/xunity";
         var url = context.GetOrCreateSetting( Id, "Url", _url );
         if( Uri.TryCreate( url, UriKind.Absolute, out var local ) && local.Host == "127.0.0.1" && local.Scheme == "http" && local.AbsolutePath == "/api/xunity" && (local.Port != 5724 || _url == url) ) _url = local.AbsoluteUri;
         _profile = ( context.GetOrCreateSetting( Id, "Profile", "" ) ?? "" ).Trim();
         _metadata = context.GetOrCreateSetting( Id, "SendMetadata", true );
         _fastPaths = ( context.GetOrCreateSetting( Id, "FastPaths", "" ) ?? "" ).Split( '|' );
         _typingPaths = ( context.GetOrCreateSetting( Id, "TypingPaths", "" ) ?? "" ).Split( '|' );
         _concurrency = Read( "Concurrency", 4, 1, 16 );
         _batch = Read( "BatchSize", 16, 1, 64 );
         DelayMs = Read( "DelayMs", 50, 0, 5000 );
         TypingDelayMs = Read( "TypingDelayMs", 120, 0, 5000 );
         MaxWaitMs = Read( "MaxWaitMs", 60000, Math.Max( 100, Math.Max( DelayMs, TypingDelayMs ) ), 120000 );
         // The legacy non-component path still expects a positive retry divisor.
         context.SetTranslationDelay( Math.Max( 100, DelayMs ) / 1000f );
      }

      private static bool Matches( string path, string[] fragments )
      {
         foreach( var fragment in fragments )
         {
            var part = fragment.Trim();
            if( part.Length > 0 && path.IndexOf( part, StringComparison.OrdinalIgnoreCase ) >= 0 ) return true;
         }
         return false;
      }

      internal int InitialDelay( object ui )
      {
         if( _typingPaths.Length == 1 && _typingPaths[0] == "" && _fastPaths.Length == 1 && _fastPaths[0] == "" )
            return DelayMs;
         try
         {
            if( ui is UnityEngine.Component )
            {
               var path = ui.GetPath();
               if( Matches( path, _typingPaths ) ) return TypingDelayMs;
               if( Matches( path, _fastPaths ) ) return 0;
            }
         }
         catch( Exception ) { /* Leave unsupported components on the normal interval. */ }
         return DelayMs;
      }

      internal AIsuCapture Capture( object ui )
      {
         var capture = new AIsuCapture();
         if( ui == null ) return capture;
         try { capture.StabilizationMs = ui.GetTextTranslationInfo()?.AIsuStabilizationMs; }
         catch( Exception ) { /* Some parser origins have no Unity extension data. */ }
         if( !_metadata ) return capture;
         capture.Component = ui.GetType().FullName;
         // IMGUI and destroyed components may have no usable hierarchy.
         try { if( ui is UnityEngine.Component ) capture.Path = ui.GetPath(); }
         catch( Exception ) { }
         try { capture.Scene = TranslationScopeHelper.GetScope( ui ); }
         catch( Exception ) { }
         return capture;
      }

      public override void OnCreateRequest( IHttpRequestCreationContext context )
      {
         var root = new JSONObject();
         AddIdentity( root );
         root["templates"] = true;
         root["from"] = context.SourceLanguage;
         root["to"] = context.DestinationLanguage;
         var items = new JSONArray();
         foreach( var info in context.UntranslatedTextInfos )
         {
            var item = new JSONObject();
            item["id"] = items.Count;
            item["text"] = info.UntranslatedText;
            var origin = info.AIsu;
            if( origin != null )
            {
               item["queueMs"] = (int)origin.Elapsed.ElapsedMilliseconds;
               if( origin.StabilizationMs.HasValue ) item["stabilizationMs"] = origin.StabilizationMs.Value;
               if( _metadata )
               {
                  item["path"] = origin.Path;
                  item["component"] = origin.Component;
                  item["scene"] = origin.Scene;
               }
            }
            if( _metadata )
            {
               item["before"] = string.Join( "", info.ContextBefore.ToArray() );
               item["after"] = string.Join( "", info.ContextAfter.ToArray() );
            }
            items.Add( item );
         }
         Requests++; Sent += items.Count;
         root["items"] = items;
         var request = new XUnityWebRequest( "POST", _url, root.ToString() );
         request.Headers[HttpRequestHeader.ContentType] = "application/json; charset=utf-8";
         request.Headers["X-AIsu"] = "1";
         context.Complete( request );
      }

      public override void OnExtractTranslation( IHttpTranslationExtractionContext context )
      {
         var result = JSON.Parse( context.Response.Data );
         var translations = new string[context.UntranslatedTextInfos.Length];
         if( result == null || !result.IsObject || result.Count != translations.Length )
            throw new FormatException( "Unexpected AIsu result count." );
         for( int i = 0; i < translations.Length; i++ )
         {
            var value = result[i.ToString( System.Globalization.CultureInfo.InvariantCulture )];
            if( value != null && value.IsObject && value["rule"].IsString )
            {
               var job = context.UntranslatedTextInfos[i].RuleJob;
               if( job != null ) job.FromRule = true;
               value = value["rule"];
            }
            if( value == null || !value.IsString || string.IsNullOrEmpty( value.Value ) )
               throw new FormatException( "Missing AIsu translation for item " + i );
            translations[i] = value.Value;
         }
         context.Complete( translations );
      }
   }

   internal sealed class AIsuCapture
   {
      internal readonly Stopwatch Elapsed = Stopwatch.StartNew();
      internal string Path = "", Component = "";
      internal int Scene = -1;
      internal int? StabilizationMs;
   }
}
