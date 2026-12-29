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
   internal sealed class AIsuEndpoint : HttpEndpoint
   {
      public override string Id => "AIsu";
      public override string FriendlyName => "AIsu (local)";
      public override int MaxConcurrency => _concurrency;
      public override int MaxTranslationsPerRequest => _batch;
      private int _concurrency = 1, _batch = 1;
      private string _url, _profile;
      private bool _metadata;
      private string[] _fastPaths, _typingPaths;
      internal int DelayMs, TypingDelayMs, MaxWaitMs;

      public override void Initialize( IInitializationContext context )
      {
         int Read( string key, int initial, int min, int max )
         {
            var value = context.GetOrCreateSetting( Id, key, initial );
            return Math.Max( min, Math.Min( max, value ) );
         }
         _url = "http://127.0.0.1:" + Read( "Port", 5724, 1, 65535 ) + "/api/xunity";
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
         root["game"] = Settings.ApplicationName ?? "";
         root["profile"] = _profile;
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
