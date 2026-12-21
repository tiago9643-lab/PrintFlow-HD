using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

[assembly:System.Reflection.AssemblyTitle("PrintFlow HD")]
[assembly:System.Reflection.AssemblyProduct("PrintFlow HD")]
[assembly:System.Reflection.AssemblyVersion("0.6.4.0")]
[assembly:System.Reflection.AssemblyFileVersion("0.6.4.0")]
namespace PrintFlowHD {
  sealed class ReleaseInfo {
    public Version Version; public string Tag,Url,Hash; public long Bytes;
  }
  static class Updater {
    public static string PendingPath,PendingArguments;
    public const string Repository="tiago9643-lab/PrintFlow-HD";
    public const string VersionText="0.6.4";
    public static readonly Version Current=new Version(VersionText);
    const long MaxInstaller=100L*1024*1024;
    static HttpWebResponse Request(string url, bool download) {
      ServicePointManager.SecurityProtocol|=(SecurityProtocolType)3072; // TLS 1.2; default validation stays enabled
      var req=(HttpWebRequest)WebRequest.Create(url);
      req.UserAgent="PrintFlow-HD/"+VersionText;req.Accept=download?"application/octet-stream":"application/vnd.github+json";
      req.Timeout=25000;req.ReadWriteTimeout=25000;req.AllowAutoRedirect=true;req.MaximumAutomaticRedirections=4;
      var response=(HttpWebResponse)req.GetResponse();
      var u=response.ResponseUri;
      if(u.Scheme!="https"||(!download&&u.Host!="api.github.com")||(download&&u.Host!="github.com"&&u.Host!="release-assets.githubusercontent.com"&&u.Host!="objects.githubusercontent.com")){
        response.Dispose();throw new IOException("Destino de atualização não autorizado.");
      }
      return response;
    }
    static object Field(Dictionary<string,object> d,string k){object v;return d.TryGetValue(k,out v)?v:null;}
    public static ReleaseInfo Check(){
      string json;
      using(var response=Request("https://api.github.com/repos/"+Repository+"/releases/latest",false))
      using(var stream=response.GetResponseStream())
      using(var memory=new MemoryStream()){
        byte[] b=new byte[8192];int n;while((n=stream.Read(b,0,b.Length))>0){if(memory.Length+n>2*1024*1024)throw new IOException("Manifesto muito grande.");memory.Write(b,0,n);}
        json=System.Text.Encoding.UTF8.GetString(memory.ToArray());
      }
      var d=new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string,object>;
      if(d==null)throw new IOException("Resposta inválida do GitHub.");
      if(object.Equals(Field(d,"draft"),true)||object.Equals(Field(d,"prerelease"),true))return null;
      string tag=Field(d,"tag_name") as string;Version version;
      if(string.IsNullOrEmpty(tag)||!tag.StartsWith("v",StringComparison.Ordinal)||!Version.TryParse(tag.Substring(1),out version)||version.Build<0||version.Revision>=0||tag!="v"+version.ToString(3))throw new IOException("Versão publicada inválida.");
      if(version<=Current)return null;
      var assets=Field(d,"assets") as object[];
      if(assets==null)throw new IOException("Nenhum instalador publicado.");
      string name="PrintFlow-HD-Setup-"+version.ToString(3)+".exe";
      foreach(var item in assets){
        var asset=item as Dictionary<string,object>;if(asset==null||!object.Equals(Field(asset,"name"),name))continue;
        string url=Field(asset,"browser_download_url") as string, digest=Field(asset,"digest") as string;
        long size=Convert.ToInt64(Field(asset,"size"),CultureInfo.InvariantCulture);
        string expected="https://github.com/"+Repository+"/releases/download/"+tag+"/"+name;
        if(url!=expected||size<=0||size>MaxInstaller||digest==null||!digest.StartsWith("sha256:",StringComparison.Ordinal)||digest.Length!=71)throw new IOException("Instalador sem metadados de integridade confiáveis.");
        string hash=digest.Substring(7);foreach(char c in hash)if(!Uri.IsHexDigit(c))throw new IOException("Hash inválido.");
        return new ReleaseInfo{Version=version,Tag=tag,Url=url,Hash=hash,Bytes=size};
      }
      throw new IOException("Instalador oficial desta versão ainda indisponível.");
    }
    public static string Download(ReleaseInfo release){
      string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PrintFlowHD","Updates",Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(dir);string path=Path.Combine(dir,"PrintFlow-HD-Setup-"+release.Version.ToString(3)+".exe");
      try {
        using(var response=Request(release.Url,true))
        using(var input=response.GetResponseStream())
        using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
          byte[] buffer=new byte[65536];int n;long total=0;
          while((n=input.Read(buffer,0,buffer.Length))>0){
            total+=n;if(total>release.Bytes)throw new IOException("Instalador maior que o tamanho publicado.");
            output.Write(buffer,0,n);
          }
          if(total!=release.Bytes)throw new IOException("Download incompleto.");
        }
        Verify(path,release);return path;
      }catch{try{File.Delete(path);Directory.Delete(dir);}catch{}throw;}
    }
    public static void Verify(string path,ReleaseInfo release){
      using(var fs=File.OpenRead(path))using(var sha=SHA256.Create()){
        if(fs.Length!=release.Bytes||!string.Equals(BitConverter.ToString(sha.ComputeHash(fs)).Replace("-",""),release.Hash,StringComparison.OrdinalIgnoreCase))
          throw new IOException("A verificação SHA-256 do instalador falhou. Nada foi executado.");
      }
    }
  }
}
