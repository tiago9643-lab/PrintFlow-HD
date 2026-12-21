using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Web.Script.Serialization;

namespace PrintFlowHD {
  static class ChromeBridgeProtocol {
    public const int MaxBytes=8192;
    public static string PipeName(){
      using(var i=WindowsIdentity.GetCurrent()){
        if(i.User==null)throw new IOException("Usuário do Windows não identificado.");
        using(var p=Process.GetCurrentProcess())return "PrintFlowHD.Chrome."+i.User.Value+"."+p.SessionId;
      }
    }
    static bool ReadExact(Stream s,byte[] b,int offset,int size){
      while(size>0){int n=s.Read(b,offset,size);if(n==0)return false;offset+=n;size-=n;}return true;
    }
    public static byte[] ReadFrame(Stream s){
      var header=new byte[4];
      int first=s.ReadByte();if(first<0)return null;header[0]=(byte)first;
      if(!ReadExact(s,header,1,3))throw new IOException("Quadro incompleto.");
      int n=BitConverter.ToInt32(header,0);
      if(n<=0||n>MaxBytes)throw new IOException("Tamanho de mensagem inválido.");
      var b=new byte[n];if(!ReadExact(s,b,0,n))throw new IOException("Quadro incompleto.");
      return b;
    }
    public static void WriteFrame(Stream s,byte[] b){
      if(b==null||b.Length<=0||b.Length>MaxBytes)throw new IOException("Mensagem inválida.");
      var header=BitConverter.GetBytes(b.Length);s.Write(header,0,4);s.Write(b,0,b.Length);s.Flush();
    }
    public static string Command(byte[] data){
      if(data==null||data.Length>MaxBytes)return "";
      try{
        var json=new JavaScriptSerializer{MaxJsonLength=MaxBytes}.DeserializeObject(new UTF8Encoding(false,true).GetString(data)) as Dictionary<string,object>;
        object type,route;
        if(json==null||!json.TryGetValue("type",out type))return "";
        if((type as string)=="config"&&json.Count==1)return "config";
        if((type as string)!="route"||json.Count!=2||!json.TryGetValue("route",out route))return "";
        string r=route as string;
        return r=="a4"||r=="thermal"||r=="unknown"||r=="idle"?r:"";
      }catch{return "";}
    }
    public static byte[] Json(object data){
      return Encoding.UTF8.GetBytes(new JavaScriptSerializer{MaxJsonLength=MaxBytes}.Serialize(data));
    }
    public static byte[] Error(string message){return Json(new {type="result",ok=false,status=message,route="unknown"});}
  }
}
