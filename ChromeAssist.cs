using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;

namespace PrintFlowHD {
  enum SmartRoute { Unknown, A4, Thermal }
  sealed class SmartConfig {
    public string A4, Thermal, A4Rules, ThermalRules;
  }
  static class SmartRules {
    public const string DefaultA4="DANFE; NF-E; NFE; A4";
    public const string DefaultThermal="PIX; CUPOM FISCAL; NFC-E; NFCE";
    static string Normalize(string input){
      var b=new StringBuilder();
      foreach(char c in (input??"").Normalize(NormalizationForm.FormD).ToUpperInvariant()){
        if(CharUnicodeInfo.GetUnicodeCategory(c)==UnicodeCategory.NonSpacingMark)continue;
        if(char.IsLetterOrDigit(c))b.Append(c);
        else if(b.Length>0&&b[b.Length-1]!=' ')b.Append(' ');
      }
      return b.ToString().Trim();
    }
    static bool Match(string text,string rules){
      string normalized=" "+Normalize(text)+" ";
      foreach(string rule in (rules??"").Split(';').Take(32)){
        string n=Normalize(rule);
        if(n.Length>=2&&n.Length<=64&&normalized.Contains(" "+n+" "))return true;
      }
      return false;
    }
    public static SmartRoute Classify(string title,SmartConfig config){
      bool a=Match(title,config.A4Rules),t=Match(title,config.ThermalRules);
      if(a==t)return SmartRoute.Unknown;
      return a?SmartRoute.A4:SmartRoute.Thermal;
    }
  }
  static class SmartPolicy {
    public static bool Enabled(Preferences p){return p.Get("smartEnabled")=="1"&&p.Get("smartA4")!=""&&p.Get("smartThermal")!=""&&!string.Equals(p.Get("smartA4"),p.Get("smartThermal"),StringComparison.OrdinalIgnoreCase);}
    public static bool RunAtLogon(Preferences p){return Enabled(p)&&p.Get("smartStartup")=="1";}
    public static SmartConfig Config(Preferences p){return new SmartConfig{A4=p.Get("smartA4"),Thermal=p.Get("smartThermal"),A4Rules=p.Get("smartA4Rules",SmartRules.DefaultA4),ThermalRules=p.Get("smartThermalRules",SmartRules.DefaultThermal)};}
  }
  sealed class ChromeResult {
    public string Status,Title,Printer;public bool Preview,Selected;
  }
  // Operates only on the foreground Chrome print preview. Never clicks Print or
  // changes the Windows default printer. No page content, network or cookies.
  sealed class ChromeAssist {
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr window,StringBuilder text,int max);
    [DllImport("user32.dll",SetLastError=true)] public static extern bool RegisterHotKey(IntPtr window,int id,uint modifiers,uint key);
    [DllImport("user32.dll",SetLastError=true)] public static extern bool UnregisterHotKey(IntPtr window,int id);
    string handled="";
    static bool Eq(string a,string b){return string.Equals((a??"").Trim(),(b??"").Trim(),StringComparison.OrdinalIgnoreCase);}
    static Condition Named(ControlType type,params string[] names){
      var nameConditions=names.Select(n=>(Condition)new PropertyCondition(AutomationElement.NameProperty,n,PropertyConditionFlags.IgnoreCase)).ToArray();
      return new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty,type),nameConditions.Length==1?nameConditions[0]:new OrCondition(nameConditions));
    }
    static bool IsVisible(AutomationElement e){try{return e!=null&&!e.Current.IsOffscreen&&e.Current.IsEnabled;}catch{return false;}}
    static AutomationElement VisibleOne(AutomationElement parent,Condition c){
      var items=parent.FindAll(TreeScope.Descendants,c);AutomationElement found=null;
      foreach(AutomationElement e in items)if(IsVisible(e)){if(found!=null)return null;found=e;}
      return found;
    }
    static string SelectedPrinter(AutomationElement combo){
      object obj;
      if(combo.TryGetCurrentPattern(SelectionPattern.Pattern,out obj)){
        var selected=((SelectionPattern)obj).Current.GetSelection();
        if(selected.Length==1)return selected[0].Current.Name;
      }
      if(combo.TryGetCurrentPattern(ValuePattern.Pattern,out obj))return ((ValuePattern)obj).Current.Value;
      return "";
    }
    static string ChromeTitle(AutomationElement root,IntPtr hwnd){
      // Read only the selected tab's title, not text within the document.
      var tabs=root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.TabItem));
      string selectedTitle=null;
      foreach(AutomationElement tab in tabs){
        if(tab.Current.IsOffscreen)continue;
        // Ignore tabs implemented inside the sales web application.
        bool browserTab=false;var current=tab;
        for(int depth=0;depth<20&&current!=null;depth++){
          if(current.Current.ControlType==ControlType.Document)break;
          if(current.Equals(root)){browserTab=true;break;}
          current=TreeWalker.ControlViewWalker.GetParent(current);
        }
        if(!browserTab)continue;
        object obj;
        if(tab.TryGetCurrentPattern(SelectionItemPattern.Pattern,out obj)&&((SelectionItemPattern)obj).Current.IsSelected){
          string name=tab.Current.Name;
          if(!string.IsNullOrWhiteSpace(name)){
            if(selectedTitle!=null)return "";
            selectedTitle=name;
          }
        }
      }
      if(selectedTitle!=null)return selectedTitle;
      var title=new StringBuilder(512);GetWindowText(hwnd,title,title.Capacity);return title.ToString();
    }
    static bool ChromeWindow(IntPtr hwnd){
      if(hwnd==IntPtr.Zero)return false;
      uint pid;GetWindowThreadProcessId(hwnd,out pid);if(pid==0)return false;
      try{using(var p=Process.GetProcessById((int)pid))return Eq(p.ProcessName,"chrome");}catch{return false;}
    }
    static AutomationElement Preview(AutomationElement root,out AutomationElement combo){
      combo=null;
      // Require a specifically named print-preview document with all three controls.
      var docs=root.FindAll(TreeScope.Descendants,Named(ControlType.Document,"Imprimir","Print","Print preview","Prévia de impressão","Visualização de impressão","Visualizar impressão"));
      AutomationElement found=null;
      foreach(AutomationElement doc in docs){
        if(!IsVisible(doc))continue;
        var dest=VisibleOne(doc,Named(ControlType.ComboBox,"Destino","Destination"));
        var print=VisibleOne(doc,Named(ControlType.Button,"Imprimir","Print"));
        var cancel=VisibleOne(doc,Named(ControlType.Button,"Cancelar","Cancel"));
        if(dest==null||print==null||cancel==null)continue;
        if(found!=null){combo=null;return null;}
        found=doc;combo=dest;
      }
      return found;
    }
    static AutomationElement FindOption(AutomationElement combo,string target){
      var candidates=combo.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty,target,PropertyConditionFlags.IgnoreCase));
      AutomationElement found=null;
      foreach(AutomationElement e in candidates){
        object sel;var ct=e.Current.ControlType;
        if(!e.Current.IsEnabled||!(ct==ControlType.ListItem||ct==ControlType.MenuItem||ct==ControlType.DataItem)||!e.TryGetCurrentPattern(SelectionItemPattern.Pattern,out sel))continue;
        if(found!=null)return null;found=e;
      }
      return found;
    }
    public ChromeResult Scan(SmartConfig config,SmartRoute requested,IntPtr requestedWindow,bool capture,CancellationToken token){
      var result=new ChromeResult{Status="Aguardando a prévia de impressão do Chrome."};
      IntPtr hwnd=GetForegroundWindow();
      if(!ChromeWindow(hwnd)){
        // Preserve the handled preview when the user briefly switches windows.
        return result;
      }
      if(requested!=SmartRoute.Unknown&&requestedWindow!=hwnd)return new ChromeResult{Status="Atalho cancelado: a janela do Chrome mudou."};
      try{
        token.ThrowIfCancellationRequested();
        var root=AutomationElement.FromHandle(hwnd);AutomationElement combo;
        var preview=Preview(root,out combo);
        if(preview==null){handled="";if(capture)result.Status="Chrome encontrado, mas a prévia não expôs os controles esperados.";return result;}
        result.Preview=true;string title=ChromeTitle(root,hwnd);
        if(capture)result.Title=title;
        result.Printer=SelectedPrinter(combo);
        string id=hwnd+":"+string.Join(".",preview.GetRuntimeId().Select(x=>x.ToString()).ToArray())+":"+title;
        if(capture){result.Status="Prévia detectada. Título local e destino exibidos para diagnóstico.";return result;}
        if(requested==SmartRoute.Unknown&&handled==id){result.Status="Prévia já analisada. Confira o destino e clique Imprimir no Chrome.";return result;}
        SmartRoute route=requested==SmartRoute.Unknown?SmartRules.Classify(title,config):requested;
        if(route==SmartRoute.Unknown){handled=id;result.Status="Tipo não identificado ou ambíguo. Use o destino manual ou Ctrl+Alt+F9/F10.";return result;}
        string target=route==SmartRoute.A4?config.A4:config.Thermal;
        if(string.IsNullOrWhiteSpace(target)){handled=id;result.Status="Configure a impressora antes.";return result;}
        if(Eq(result.Printer,target)){handled=id;result.Selected=true;result.Status="Destino correto: "+target+". Confira e imprima.";return result;}
        // Confirm that the configured queue still exists locally.
        if(!System.Drawing.Printing.PrinterSettings.InstalledPrinters.Cast<string>().Any(p=>Eq(p,target))){handled=id;result.Status="Fila configurada não encontrada. Atualize as impressoras.";return result;}
        token.ThrowIfCancellationRequested();if(GetForegroundWindow()!=hwnd)return result;
        object expand;bool opened=false;
        AutomationElement option=FindOption(combo,target);
        try{
        if(option==null&&combo.TryGetCurrentPattern(ExpandCollapsePattern.Pattern,out expand)){
          var exp=(ExpandCollapsePattern)expand;
          if(exp.Current.ExpandCollapseState==ExpandCollapseState.Collapsed){
            token.ThrowIfCancellationRequested();exp.Expand();opened=true;
            Thread.Sleep(180);
            option=FindOption(combo,target);
          }
        }
          if(option==null){handled=id;result.Status="Destino não aparece entre as impressoras recentes. Selecione '"+target+"' uma vez no Chrome.";return result;}
          token.ThrowIfCancellationRequested();
          if(GetForegroundWindow()!=hwnd)return result;
          object sel;
          if(!option.TryGetCurrentPattern(SelectionItemPattern.Pattern,out sel)){handled=id;result.Status="O Chrome não expôs uma opção selecionável. Use o destino manual.";return result;}
          ((SelectionItemPattern)sel).Select();
          Thread.Sleep(250);
          handled=id;
          // Read again; a selection call alone is not confirmation.
          if(GetForegroundWindow()==hwnd){
            AutomationElement fresh;var p2=Preview(AutomationElement.FromHandle(hwnd),out fresh);
            if(p2!=null&&Eq(SelectedPrinter(fresh),target)){result.Selected=true;result.Printer=target;result.Status="Selecionado: "+target+". Confira e clique Imprimir.";return result;}
          }
          result.Status="Seleção solicitada; o Chrome não confirmou o destino. Confira manualmente.";return result;
        }finally{
          if(opened&&GetForegroundWindow()==hwnd){try{object exp;if(combo.TryGetCurrentPattern(ExpandCollapsePattern.Pattern,out exp)){var pattern=(ExpandCollapsePattern)exp;if(pattern.Current.ExpandCollapseState==ExpandCollapseState.Expanded)pattern.Collapse();}}catch{}}
        }
      }catch(OperationCanceledException){return result;}
      catch(Exception){result.Status="Não foi possível interagir com a prévia. Confira a impressora manualmente.";return result;}
    }
  }
}
