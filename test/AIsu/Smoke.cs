using System;
using System.Reflection;
using System.IO;
using ExIni;
using XUnity.AutoTranslator.Plugin.Core;
using System.Threading;
using XUnity.AutoTranslator.Plugin.Core.Endpoints;
using XUnity.AutoTranslator.Plugin.Core.Endpoints.Http;
using XUnity.AutoTranslator.Plugin.Core.Web;

// Run from the Node smoke fixture. Uses the built Mono assembly and XUnity HTTP transport.
sealed class Smoke : IPluginEnvironment, IInitializationContext, IHttpRequestCreationContext, IHttpTranslationExtractionContext
{
   public string ConfigPath {get;} = Path.GetTempFileName();
   public string TranslationPath => "";
   public bool AllowDefaultInitializeHarmonyDetourBridge => false;
   public IniFile Preferences {get;} = new IniFile();
   public void SaveConfig() => Preferences.Save(ConfigPath);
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
   public void SetSetting<T>(string s, string k, T v) => Preferences[s][k].Value = v.ToString();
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
      try
      {
         var core = "XUnity.AutoTranslator.Plugin.Core.";
         var env = asm.GetType(core+"PluginEnvironment",true);
         env.GetField("Current").SetValue(null,c);
         var type = endpoint.GetType();
         var snapshot = type.GetMethod("Snapshot",flags);
         var settings = (SimpleJSON.JSONNode)snapshot.Invoke(endpoint,null);
         settings["DelayMs"]=17;
         settings["MaxCharactersPerTranslation"]=200;
         settings["SendMetadata"]=false;
         type.GetMethod("Configure",flags).Invoke(endpoint,new object[]{SimpleJSON.JSON.Parse(settings.ToString())});
         var saved = IniFile.FromFile(c.ConfigPath);
         if(saved["AIsu"]["DelayMs"].Value!="17" || saved["Behaviour"]["MaxCharactersPerTranslation"].Value!="200")
            throw new Exception("Config write failed");
         var body = type.GetMethod("PollBody",flags).Invoke(endpoint,null).ToString();
         var request = new XUnityWebRequest("POST","http://127.0.0.1:"+c.port+"/api/poll",body);
         request.Headers["X-AIsu"]="1";
         var reply = new XUnityWebClient().Send(request);
         for(int i=0;i<500 && reply.keepWaiting;i++)Thread.Sleep(10);
         if(reply.Data!="{}")throw new Exception("Poll failed "+reply.Data,reply.Error);
         File.WriteAllText(c.ConfigPath,"開始=Start\nbad=   \n開始=\nmissing\nbroken=\\uZZZZ\n終了=End\\nnow\n");
         var cache = asm.GetType(core+"TextTranslationCache",true);
         var entries = (System.Collections.Generic.Dictionary<string,string>)cache.GetMethod("ReadAIsuFile",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{c.ConfigPath});
         if(entries.Count!=2 || entries["開始"]!="Start" || entries["終了"]!="End\nnow")throw new Exception("Invalid file parsing");
      }
      finally { File.Delete(c.ConfigPath); }
      Console.WriteLine("AIsu debounce, bridge, file parsing and HTTP round trip passed");
   }
}
