using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using System.Security.Principal;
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
    // Use only Windows' signed reg.exe if Windows requires elevation. Target the
    // original signed-in user's hive, even if UAC uses another admin account.
    // No ACL changes, no HKLM writes, no bypass of conflicting policy.
    internal static string PolicyArguments(string sid,bool enable){
      if(string.IsNullOrWhiteSpace(sid))throw new IOException("Não foi possível identificar o usuário do Windows.");
      SecurityIdentifier identity;
      try{identity=new SecurityIdentifier(sid);}catch(ArgumentException){throw new IOException("Identidade do Windows inválida.");}
      string key=@"HKEY_USERS\"+identity.Value+"\\"+ChromeKey;
      return (enable?"add ":"delete ")+"\""+key+"\" /v "+ChromeValue+(enable?" /t REG_DWORD /d 1 /f":" /f");
    }
    static void ElevatedPolicy(bool enable){
      CheckMachinePolicy();
      // Never override a contrary configuration, including a change since the
      // initial check. If the existing value already satisfies the request, stop.
      int? current=Dword(Registry.CurrentUser,ChromeKey,ChromeValue);
      if(current.HasValue&&current.Value!=1)throw new IOException("Existe política de impressão incompatível do administrador. Não foi alterada.");
      if(enable&&current==1||!enable&&!current.HasValue)return;
      string sid;
      using(var identity=WindowsIdentity.GetCurrent()){sid=identity.User==null?"":identity.User.Value;}
      var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"reg.exe"),PolicyArguments(sid,enable)){
        UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden
      };
      try{
        using(var process=Process.Start(info)){
          if(process==null)throw new IOException("O Windows não iniciou a configuração.");
          process.WaitForExit();
          int? actual=Dword(Registry.CurrentUser,ChromeKey,ChromeValue);
          if(process.ExitCode!=0||(enable?actual!=1:actual.HasValue))throw new IOException("O administrador não autorizou a política de impressão do Chrome. Nenhuma restrição será contornada.");
        }
      }catch(Win32Exception e){if(e.NativeErrorCode==1223)throw new IOException("Autorização de administrador cancelada. Modo automático não ativado.");throw;}
    }
    static void WritePolicy(bool allowElevation){
      try{
        using(var key=Registry.CurrentUser.CreateSubKey(ChromeKey)){
          if(key==null)throw new IOException("Não foi possível configurar o Chrome.");
          var existing=key.GetValue(ChromeValue);
          if(existing!=null&&(key.GetValueKind(ChromeValue)!=RegistryValueKind.DWord||!object.Equals(existing,1)))throw new IOException("Existe política de impressão incompatível do administrador. Não foi alterada.");
          key.SetValue(ChromeValue,1,RegistryValueKind.DWord);
        }
      }catch(UnauthorizedAccessException){if(!allowElevation)throw;ElevatedPolicy(true);}
      catch(SecurityException){if(!allowElevation)throw;ElevatedPolicy(true);}
      if(Dword(Registry.CurrentUser,ChromeKey,ChromeValue)!=1)throw new IOException("Não foi possível confirmar a política do Chrome.");
    }
    static void RestoreSetting(int? previous,bool allowElevation){
      // A pre-existing value of 1 already belonged to the user/administrator.
      if(previous.HasValue||Dword(Registry.CurrentUser,ChromeKey,ChromeValue)!=1)return;
      try{using(var key=Registry.CurrentUser.OpenSubKey(ChromeKey,true)){if(key!=null)key.DeleteValue(ChromeValue,false);}}
      catch(UnauthorizedAccessException){if(!allowElevation)throw;ElevatedPolicy(false);}
      catch(SecurityException){if(!allowElevation)throw;ElevatedPolicy(false);}
      if(Dword(Registry.CurrentUser,ChromeKey,ChromeValue)==1)throw new IOException("A política ainda está ativa. Autorize sua restauração como administrador.");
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
          return (int)state.GetValue("Active",0)==1&&Dword(Registry.CurrentUser,ChromeKey,ChromeValue)==1;
        }
      }
    }
    public static void Enable(bool allowElevation=false){
      lock(Gate){
        CheckMachinePolicy();
        using(var state=State()){
          if((int)state.GetValue("Active",0)==1){
            if(Dword(Registry.CurrentUser,ChromeKey,ChromeValue)!=1)throw new IOException("As configurações foram alteradas fora do PrintFlow; desative e ative novamente.");
            return;
          }
          int? chrome=Dword(Registry.CurrentUser,ChromeKey,ChromeValue);
          if(chrome.HasValue&&chrome.Value!=1)throw new IOException("Já existe política do Chrome que desativa o uso da impressora padrão. Não foi sobrescrita.");
          state.SetValue("ChromeHadValue",chrome.HasValue?1:0,RegistryValueKind.DWord);
          state.SetValue("ChromeBefore",chrome??0,RegistryValueKind.DWord);
          state.SetValue("Active",1,RegistryValueKind.DWord);
          try{if(chrome!=1)WritePolicy(allowElevation);}
          catch{
            try{RestoreSetting(chrome,allowElevation);state.SetValue("Active",0,RegistryValueKind.DWord);}catch{}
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
    public static void Disable(bool allowElevation=false){
      lock(Gate){
        Restore();
        using(var state=State()){
          if((int)state.GetValue("Active",0)!=1)return;
          RestoreSetting((int)state.GetValue("ChromeHadValue",0)==1?(int?)(int)state.GetValue("ChromeBefore",0):null,allowElevation);
          state.SetValue("Active",0,RegistryValueKind.DWord);
        }
      }
    }
    public static string Target(SmartRoute route,SmartConfig config){return route==SmartRoute.A4?config.A4:route==SmartRoute.Thermal?config.Thermal:"";}
  }
}
