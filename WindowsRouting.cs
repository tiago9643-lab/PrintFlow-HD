using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace PrintFlowHD {
  // Run only at the user's explicit opt-in. Change only the current user's
  // Chrome policy and printer default, never machine-wide settings.
  static class WindowsRouting {
    const string ChromeKey=@"Software\Policies\Google\Chrome";
    const string ChromeValue="PrintPreviewUseSystemDefaultPrinter";
    const string PrintKey=@"Software\Microsoft\Windows NT\CurrentVersion\Windows";
    const string PrintValue="LegacyDefaultPrinterMode";
    const string StateKey=@"Software\PrintFlowHD\WindowsRouting";
    static readonly object Gate=new object();
    [DllImport("winspool.drv",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool GetDefaultPrinter(StringBuilder name,ref uint size);
    [DllImport("winspool.drv",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool SetDefaultPrinter(string name);
    static bool Eq(string a,string b){return string.Equals(a??"",b??"",StringComparison.OrdinalIgnoreCase);}
    static RegistryKey State(){return Registry.CurrentUser.CreateSubKey(StateKey);}
    static int? Dword(RegistryKey root,string path,string name){
      using(var key=root.OpenSubKey(path)){
        if(key==null||key.GetValue(name)==null)return null;
        if(key.GetValueKind(name)!=RegistryValueKind.DWord)throw new IOException("Configuração de impressão existente tem tipo incompatível: "+name);
        return (int)key.GetValue(name);
      }
    }
    static void Write(string path,string name,int value){
      using(var key=Registry.CurrentUser.CreateSubKey(path)){if(key==null)throw new IOException("Não foi possível configurar "+name);key.SetValue(name,value,RegistryValueKind.DWord);}
    }
    static void RestoreSetting(string path,string name,int? previous){
      // Do not overwrite a setting changed by another administrator/program.
      if(Dword(Registry.CurrentUser,path,name)!=1)return;
      if(!previous.HasValue){using(var key=Registry.CurrentUser.OpenSubKey(path,true)){if(key!=null)key.DeleteValue(name,false);}}
      else Write(path,name,previous.Value);
    }
    public static string Current(){
      uint size=0;GetDefaultPrinter(null,ref size);
      if(size==0)return "";
      var b=new StringBuilder((int)size);
      if(!GetDefaultPrinter(b,ref size))throw new Win32Exception(Marshal.GetLastWin32Error());
      return b.ToString();
    }
    static bool Exists(string name){
      if(string.IsNullOrWhiteSpace(name))return false;
      foreach(string p in System.Drawing.Printing.PrinterSettings.InstalledPrinters)if(Eq(p,name))return true;
      return false;
    }
    static void Set(string name){
      if(!Exists(name))throw new IOException("Fila indisponível: "+name);
      if(!SetDefaultPrinter(name))throw new Win32Exception(Marshal.GetLastWin32Error());
      if(!Eq(Current(),name))throw new IOException("Windows não confirmou a impressora padrão.");
    }
    static void CheckMachinePolicy(){
      foreach(var view in new[]{RegistryView.Registry64,RegistryView.Registry32}){
        using(var h=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,view)){
          int? machine=Dword(h,ChromeKey,ChromeValue);
          if(machine.HasValue&&machine.Value!=1)throw new IOException("Chrome possui uma política de impressão do administrador incompatível. Não alterada.");
        }
      }
    }
    public static bool Enabled(){
      lock(Gate){
        using(var state=State()){
          return (int)state.GetValue("Active",0)==1&&Dword(Registry.CurrentUser,ChromeKey,ChromeValue)==1&&Dword(Registry.CurrentUser,PrintKey,PrintValue)==1;
        }
      }
    }
    public static void Enable(){
      lock(Gate){
        CheckMachinePolicy();
        using(var state=State()){
          if((int)state.GetValue("Active",0)==1){
            if(Dword(Registry.CurrentUser,ChromeKey,ChromeValue)!=1||Dword(Registry.CurrentUser,PrintKey,PrintValue)!=1)throw new IOException("As configurações foram alteradas fora do PrintFlow; desative e ative novamente.");
            return;
          }
          int? chrome=Dword(Registry.CurrentUser,ChromeKey,ChromeValue),windows=Dword(Registry.CurrentUser,PrintKey,PrintValue);
          if(chrome.HasValue&&chrome.Value!=1)throw new IOException("Já existe política do Chrome que desativa o uso da impressora padrão. Não foi sobrescrita.");
          state.SetValue("ChromeHadValue",chrome.HasValue?1:0,RegistryValueKind.DWord);
          state.SetValue("WindowsHadValue",windows.HasValue?1:0,RegistryValueKind.DWord);
          state.SetValue("ChromeBefore",chrome??0,RegistryValueKind.DWord);
          state.SetValue("WindowsBefore",windows??0,RegistryValueKind.DWord);
          state.SetValue("Active",1,RegistryValueKind.DWord);
          try{Write(ChromeKey,ChromeValue,1);Write(PrintKey,PrintValue,1);}
          catch{
            try{RestoreSetting(ChromeKey,ChromeValue,chrome);RestoreSetting(PrintKey,PrintValue,windows);state.SetValue("Active",0,RegistryValueKind.DWord);}catch{}
            throw;
          }
        }
      }
    }
    // Record ownership before changing the user's default, so a crash can be
    // recovered on the next launch. Never overwrite a new choice by another app.
    public static string Route(string target,CancellationToken token){
      lock(Gate){
        token.ThrowIfCancellationRequested();
        if(!Enabled())throw new IOException("Modo automático do Windows não está ativo. Salve a configuração.");
        using(var state=State()){
          string actual=Current(),last=(string)state.GetValue("Last","");
          if(Eq(actual,target))return actual;
          if(string.IsNullOrWhiteSpace(actual))throw new IOException("Defina uma impressora inicial no Windows antes de ativar o modo automático.");
          if(!Exists(target))throw new IOException("Fila indisponível: "+target);
          if(!Eq(actual,last)){
            state.SetValue("Original",actual,RegistryValueKind.String);
          }
          state.SetValue("Last",target,RegistryValueKind.String);
          token.ThrowIfCancellationRequested();
          try{Set(target);return target;}
          catch{try{if(!Eq(Current(),target))state.SetValue("Last",last,RegistryValueKind.String);}catch{}throw;}
        }
      }
    }
    public static void Restore(){
      lock(Gate){
        using(var state=State()){
          string last=(string)state.GetValue("Last",""),original=(string)state.GetValue("Original","");
          if(last=="")return;
          string actual=Current();
          // If another app/user changed default, preserve that choice.
          if(Eq(actual,last)&&original!=""&&!Eq(original,last)){
            if(!Exists(original))throw new IOException("Impressora anterior não está instalada: "+original);
            Set(original);
          }
          state.DeleteValue("Last",false);state.DeleteValue("Original",false);
        }
      }
    }
    public static void Disable(){
      lock(Gate){
        Restore();
        using(var state=State()){
          if((int)state.GetValue("Active",0)!=1)return;
          RestoreSetting(ChromeKey,ChromeValue,(int)state.GetValue("ChromeHadValue",0)==1?(int?)(int)state.GetValue("ChromeBefore",0):null);
          RestoreSetting(PrintKey,PrintValue,(int)state.GetValue("WindowsHadValue",0)==1?(int?)(int)state.GetValue("WindowsBefore",0):null);
          state.SetValue("Active",0,RegistryValueKind.DWord);
        }
      }
    }
    public static string Target(SmartRoute route,SmartConfig config){return route==SmartRoute.A4?config.A4:route==SmartRoute.Thermal?config.Thermal:"";}
  }
}
