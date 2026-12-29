using System;
using System.Reflection;
using System.Threading;
using XUnity.AutoTranslator.Plugin.Core.Endpoints;
using XUnity.AutoTranslator.Plugin.Core.Endpoints.Http;
using XUnity.AutoTranslator.Plugin.Core.Web;

// Run from the Node smoke fixture. Uses the built Mono assembly and XUnity HTTP transport.
sealed class Smoke : IInitializationContext, IHttpRequestCreationContext, IHttpTranslationExtractionContext
{
   public string TranslatorDirectory => "";
   public string SourceLanguage => "ja";
   public string DestinationLanguage => "en";
   public object UserState { get; set; }
   public XUnityWebRequest Request { get; private set; }
   public XUnityWebResponse Response { get; private set; }
   public UntranslatedTextInfo[] UntranslatedTextInfos { get; private set; }
   public UntranslatedTextInfo UntranslatedTextInfo => UntranslatedTextInfos[0];
   public string[] UntranslatedTexts => new[] { "開始", "終了" };
   public string UntranslatedText => UntranslatedTexts[0];
   private int port;
   private string[] results;
   public T GetOrCreateSetting<T>(string section, string key, T value) =>
      key == "Port" ? (T)(object)port : key == "Profile" ? (T)(object)"Smoke" : value;
   public T GetOrCreateSetting<T>(string section, string key) => throw new NotSupportedException();
   public void SetSetting<T>(string s, string k, T v) => throw new NotSupportedException();
   public void DisableCertificateChecksFor(params string[] hosts) => throw new NotSupportedException();
   public void DisableSpamChecks() => throw new NotSupportedException();
   public void SetTranslationDelay(float seconds) { if(seconds < 0.1f) throw new Exception(); }
   public void Complete(XUnityWebRequest request) => Request = request;
   public void Complete(string[] translations) => results = translations;
   public void Complete(string translation) => throw new NotSupportedException();
   public void Fail(string reason, Exception e) => throw new Exception(reason, e);
   public void Fail(string reason) => throw new Exception(reason);

   static void Main(string[] args)
   {
      var c = new Smoke { port = int.Parse(args[0]) };
      var asm = typeof(HttpEndpoint).Assembly;
      var ns = typeof(HttpEndpoint).Namespace.Replace(".Http", ".");
      var flags = BindingFlags.NonPublic | BindingFlags.Instance;
      var timer = asm.GetType(ns + "AIsuStability", true);
      var stable = Activator.CreateInstance(timer, flags, null, new object[]{"a", 50, 120}, null);
      bool Ready(string s, long t) => (bool)timer.GetMethod("Ready", flags).Invoke(stable, new object[]{s, t});
      if(Ready("a", 49) || !Ready("a", 50) || Ready("ab", 60) || Ready("abc", 100)
         || Ready("abc", 219) || !Ready("abc", 220)) throw new Exception("Debounce failure");
      stable = Activator.CreateInstance(timer, flags, null, new object[]{"x", 0, 100}, null);
      if(!Ready("x", 0) || Ready("xy", 0) || Ready("xy", 99) || !Ready("xy", 100))
         throw new Exception("Zero delay or restart failure");
      var endpoint = (HttpEndpoint)Activator.CreateInstance(asm.GetType(ns + "AIsuEndpoint", true));
      endpoint.Initialize(c);
      c.UntranslatedTextInfos = Array.ConvertAll(c.UntranslatedTexts, text =>
         (UntranslatedTextInfo)Activator.CreateInstance(typeof(UntranslatedTextInfo), flags, null, new object[]{text}, null));
      c.UntranslatedTextInfo.ContextBefore.Add("前");
      endpoint.OnCreateRequest(c);
      c.Response = new XUnityWebClient().Send(c.Request);
      for(int i = 0; i < 500 && c.Response.keepWaiting; i++) Thread.Sleep(10);
      if(c.Response.keepWaiting || c.Response.Error != null) throw new Exception("HTTP failure", c.Response.Error);
      endpoint.OnExtractTranslation(c);
      if(c.results.Length != 2 || c.results[0] != "Start\n\"test\"" || c.results[1] != "End")
         throw new Exception("Incorrect result mapping");
      var responseData = typeof(XUnityWebResponse).GetProperty("Data").GetSetMethod(true);
      responseData.Invoke(c.Response, new object[]{"{\"1\":\"second\",\"0\":\"first\"}"});
      endpoint.OnExtractTranslation(c);
      if(c.results[0] != "first" || c.results[1] != "second") throw new Exception("Reordered results");
      foreach(var json in new[]{"{}", "{\"0\":\"ok\",\"2\":\"unexpected\"}", "{\"0\":\"ok\",\"1\":\"\"}"})
      {
         responseData.Invoke(c.Response, new object[]{json});
         try { endpoint.OnExtractTranslation(c); }
         catch(FormatException) { continue; }
         throw new Exception("Invalid batch accepted");
      }
      Console.WriteLine("AIsu debounce and Mono HTTP round trip passed");
   }
}
