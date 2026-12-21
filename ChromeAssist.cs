using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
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
    // Focus NFe places the 44-digit invoice key in DANFE PDF filenames.
    // Read only its two model digits, not the fiscal identity. Never save URL.
    public static SmartRoute FocusModel(string address){
      if(string.IsNullOrWhiteSpace(address))return SmartRoute.Unknown;
      string input=address.Trim();
      if(input.IndexOf("://",StringComparison.Ordinal)<0)input="https://"+input;
      Uri uri;
      if(!Uri.TryCreate(input,UriKind.Absolute,out uri)||(uri.Scheme!="https"&&uri.Scheme!="http"))return SmartRoute.Unknown;
      if(!(uri.Host.Equals("focusnfe.com.br",StringComparison.OrdinalIgnoreCase)||uri.Host.EndsWith(".focusnfe.com.br",StringComparison.OrdinalIgnoreCase)))return SmartRoute.Unknown;
      if(!string.IsNullOrEmpty(uri.UserInfo))return SmartRoute.Unknown;
      var match=Regex.Match(uri.AbsolutePath,@"/(?:DANFEs?|DANFCes?)/([0-9]{44})\.pdf$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
      if(!match.Success)return SmartRoute.Unknown;
      string model=match.Groups[1].Value.Substring(20,2);
      return model=="55"?SmartRoute.A4:model=="65"?SmartRoute.Thermal:SmartRoute.Unknown;
    }
    public static SmartRoute Classify(string title,string address,SmartConfig config){
      SmartRoute byModel=FocusModel(address);
      if(byModel!=SmartRoute.Unknown)return byModel;
      SmartRoute byTitle=Classify(title,config),byPath=SmartRoute.Unknown;
      // Recognize only whole, explicit path segments; ignore host, query and IDs.
      Uri uri;
      if(!string.IsNullOrWhiteSpace(address)&&Uri.TryCreate(address.Contains("://")?address:"https://"+address,UriKind.Absolute,out uri)&&(uri.Scheme=="http"||uri.Scheme=="https")){
        foreach(string segment in uri.AbsolutePath.Split('/')){
          string n=Normalize(segment);
          SmartRoute candidate=new[]{"PIX","COMPROVANTE PIX","CUPOM FISCAL","NFC E","NFCE"}.Contains(n)?SmartRoute.Thermal:
            new[]{"DANFE","NF E","NFE"}.Contains(n)?SmartRoute.A4:SmartRoute.Unknown;
          if(candidate==SmartRoute.Unknown)continue;
          if(byPath!=SmartRoute.Unknown&&byPath!=candidate)return SmartRoute.Unknown;
          byPath=candidate;
        }
      }
      if(byPath!=SmartRoute.Unknown&&byTitle!=SmartRoute.Unknown&&byPath!=byTitle)return SmartRoute.Unknown;
      return byPath!=SmartRoute.Unknown?byPath:byTitle;
    }
    public static SmartRoute Classify(string title,SmartConfig config){
      bool a=Match(title,config.A4Rules),t=Match(title,config.ThermalRules);
      if(a==t)return SmartRoute.Unknown;
      return a?SmartRoute.A4:SmartRoute.Thermal;
    }
  }
  static class SmartPolicy {
    public static bool Enabled(Preferences p){return p.Get("smartEnabled")=="1"&&p.Get("smartA4")!=""&&p.Get("smartThermal")!=""&&!string.Equals(p.Get("smartA4"),p.Get("smartThermal"),StringComparison.OrdinalIgnoreCase);}
    public static bool WindowsMode(Preferences p){return Enabled(p)&&p.Get("smartWindowsConsent")=="1";}
    public static bool RunAtLogon(Preferences p){return Enabled(p)&&p.Get("smartStartup")=="1";}
    public static SmartConfig Config(Preferences p){return new SmartConfig{A4=p.Get("smartA4"),Thermal=p.Get("smartThermal"),A4Rules=p.Get("smartA4Rules",SmartRules.DefaultA4),ThermalRules=p.Get("smartThermalRules",SmartRules.DefaultThermal)};}
  }
  sealed class ChromeResult {
    public string Status,Printer,Details;public bool Preview,Selected,Chrome;
  }
  // Operates only on the foreground Chrome print preview. Never clicks Print or
  // changes the Windows default printer. No page content, network or cookies.
  // Reads the browser address only in memory for a supported fiscal PDF model.
  sealed class ChromeAssist {
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr window,StringBuilder text,int max);
    static bool Eq(string a,string b){return string.Equals((a??"").Trim(),(b??"").Trim(),StringComparison.OrdinalIgnoreCase);}
    static Condition Named(ControlType type,params string[] names){
      var nameConditions=names.Select(n=>(Condition)new PropertyCondition(AutomationElement.NameProperty,n,PropertyConditionFlags.IgnoreCase)).ToArray();
      return new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty,type),nameConditions.Length==1?nameConditions[0]:new OrCondition(nameConditions));
    }
    static bool IsVisible(AutomationElement e){try{return e!=null&&!e.Current.IsOffscreen;}catch{return false;}}
    static AutomationElement VisibleOne(AutomationElement parent,Condition c){
      var items=parent.FindAll(TreeScope.Descendants,c);AutomationElement found=null;
      foreach(AutomationElement e in items)if(IsVisible(e)){if(found!=null)return null;found=e;}
      return found;
    }
    static string ValueOf(AutomationElement e){
      object p;
      try{if(e!=null&&e.TryGetCurrentPattern(ValuePattern.Pattern,out p))return ((ValuePattern)p).Current.Value??"";}catch(ElementNotAvailableException){}catch(InvalidOperationException){}
      return "";
    }
    static bool NativeBrowserElement(AutomationElement e,AutomationElement root){
      for(int depth=0;depth<24&&e!=null;depth++){
        if(e.Current.ControlType==ControlType.Document)return false;
        if(e.Equals(root))return true;
        e=TreeWalker.ControlViewWalker.GetParent(e);
      }
      return false;
    }
    static string ChromeAddress(AutomationElement root){
      // Only Chrome's native address bar. No web page text or clipboard.
      var names=new[]{"Address and search bar","Address bar","Barra de endereço e pesquisa","Barra de endereço e de pesquisa","Barra de endereços e pesquisa","Barra de endereço","Barra de endereços"};
      var candidates=root.FindAll(TreeScope.Descendants,new OrCondition(Named(ControlType.Edit,names),Named(ControlType.ComboBox,names)));
      string address="";
      foreach(AutomationElement e in candidates){
        if(!NativeBrowserElement(e,root))continue;
        string value=ValueOf(e);
        if(string.IsNullOrWhiteSpace(value))continue;
        if(address!=""&&!Eq(address,value))return "";
        address=value;
      }
      return address;
    }
    static string SelectedPrinter(AutomationElement combo){
      object obj;
      if(combo.TryGetCurrentPattern(SelectionPattern.Pattern,out obj)){
        var selected=((SelectionPattern)obj).Current.GetSelection();
        if(selected.Length==1)return selected[0].Current.Name;
      }
      string value=ValueOf(combo);
      if(!string.IsNullOrWhiteSpace(value))return value;
      // In some versions the selected HTML option is a child.
      var items=combo.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.IsSelectionItemPatternAvailableProperty,true));
      string item="";
      foreach(AutomationElement e in items){
        if(e.TryGetCurrentPattern(SelectionItemPattern.Pattern,out obj)&&((SelectionItemPattern)obj).Current.IsSelected){
          if(item!="")return "";
          item=e.Current.Name;
        }
      }
      return item;
    }
    static SmartRoute DocumentModel(AutomationElement root){
      // Fallback when modal print preview makes the native address unavailable.
      // Use only visible accessibility documents whose value is a known Focus PDF URL.
      var docs=root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Document));
      SmartRoute found=SmartRoute.Unknown;int checkedDocs=0;
      foreach(AutomationElement doc in docs){
        if(!IsVisible(doc)||++checkedDocs>30)continue;
        SmartRoute route=SmartRules.FocusModel(ValueOf(doc));
        if(route==SmartRoute.Unknown)continue;
        if(found!=SmartRoute.Unknown&&found!=route)return SmartRoute.Unknown;
        found=route;
      }
      return found;
    }
    static string ChromeTitle(AutomationElement root,IntPtr hwnd){
      // Read only the selected tab's title, not text within the document.
      var tabs=root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.TabItem));
      string selectedTitle=null;
      foreach(AutomationElement tab in tabs){
        if(tab.Current.IsOffscreen)continue;
        // Ignore tabs implemented inside the sales web application.
        if(!NativeBrowserElement(tab,root))continue;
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
    public static bool IsChromeForeground(){return ChromeWindow(GetForegroundWindow());}
    static bool ChromeWindow(IntPtr hwnd){
      if(hwnd==IntPtr.Zero)return false;
      uint pid;GetWindowThreadProcessId(hwnd,out pid);if(pid==0)return false;
      try{using(var p=Process.GetProcessById((int)pid))return Eq(p.ProcessName,"chrome");}catch{return false;}
    }
    static readonly Condition Destination=Named(ControlType.ComboBox,"Destino","Destination");
    static readonly Condition PrintButton=Named(ControlType.Button,"Imprimir","Print","Salvar","Save");
    static readonly Condition CancelButton=Named(ControlType.Button,"Cancelar","Cancel");
    static readonly Condition Pages=Named(ControlType.ComboBox,"Páginas","Pages","Paginas");
    static readonly Condition Copies=new OrCondition(Named(ControlType.Edit,"Cópias","Copies","Copias"),Named(ControlType.Spinner,"Cópias","Copies","Copias"));
    static bool PreviewDocument(AutomationElement e){
      var type=e.Current.ControlType;
      string n=e.Current.Name;
      if(new[]{"Print preview","Print preview dialog","Prévia de impressão","Visualização de impressão","Visualizar impressão","Caixa de diálogo de visualização de impressão","Caixa de diálogo da visualização de impressão","Caixa de diálogo de impressão"}.Any(x=>Eq(x,n))&&(type==ControlType.Document||type==ControlType.Pane||type==ControlType.Group||type==ControlType.Window))return true;
      if(type!=ControlType.Document)return false;
      if(Eq(n,"Imprimir")||Eq(n,"Print"))return true;
      // Chromium's UIA document value may be chrome://print/ regardless of title.
      string v=ValueOf(e);
      return Eq(v,"chrome://print/")||Eq(v,"chrome://print");
    }
    static AutomationElement Preview(AutomationElement root,out AutomationElement combo,out string details){
      combo=null;details="";
      var all=root.FindAll(TreeScope.Descendants,Destination);
      int visible=0,validated=0;
      AutomationElement found=null;
      foreach(AutomationElement dest in all){
        if(!IsVisible(dest))continue;
        visible++;
        var current=TreeWalker.ControlViewWalker.GetParent(dest);
        for(int depth=0;current!=null&&depth<16&&!current.Equals(root);depth++){
          bool named=PreviewDocument(current);
          var print=VisibleOne(current,PrintButton);
          var cancel=VisibleOne(current,CancelButton);
          // Allow a differently named WebUI document/pane only when the actual
          // print-preview settings also exist. Never select on a bare combo.
          if(print!=null&&cancel!=null&&(named||(VisibleOne(current,Pages)!=null&&VisibleOne(current,Copies)!=null))){
            if(found!=null){combo=null;details="Mais de uma prévia compatível.";return null;}
            found=current;combo=dest;validated++;break;
          }
          current=TreeWalker.ControlViewWalker.GetParent(current);
        }
      }
      details="Controles Destino visíveis: "+visible+" | Prévias reconhecidas: "+validated;
      return found;
    }
    DateTime idleSince=DateTime.MinValue;
    public ChromeResult PrepareDefault(SmartConfig config,CancellationToken token){
      var result=new ChromeResult{Status="Aguardando um documento no Chrome."};
      token.ThrowIfCancellationRequested();
      IntPtr hwnd=GetForegroundWindow();
      try{
        SmartRoute route=SmartRoute.Unknown;AutomationElement root=null;
        if(ChromeWindow(hwnd)){
          result.Chrome=true;
          root=AutomationElement.FromHandle(hwnd);
          string address=ChromeAddress(root);
          route=SmartRules.FocusModel(address);
          if(route==SmartRoute.Unknown&&(string.IsNullOrWhiteSpace(address)||address.StartsWith("chrome://print",StringComparison.OrdinalIgnoreCase)))route=DocumentModel(root);
          if(route==SmartRoute.Unknown)route=SmartRules.Classify(ChromeTitle(root,hwnd),address,config);
        }
        if(route==SmartRoute.Unknown){
          if(idleSince==DateTime.MinValue)idleSince=DateTime.UtcNow;
          // Buffer transient focus/title changes during opening of the PDF.
          if(DateTime.UtcNow-idleSince>=TimeSpan.FromSeconds(2)){token.ThrowIfCancellationRequested();WindowsRouting.Restore();}
          result.Status=result.Chrome?"Documento ainda não identificado. Não altera o destino sem identificação.":"Fora do Chrome: restaurando a impressora anterior.";
          return result;
        }
        idleSince=DateTime.MinValue;
        string target=WindowsRouting.Target(route,config);
        result.Details=(route==SmartRoute.A4?"Documento A4/DANFE":"Cupom/Pix")+" | Destino previsto: "+target;
        // Pre-arm the Windows default as soon as the browser document is known,
        // before inspecting the preview, which may not have opened yet.
        token.ThrowIfCancellationRequested();if(GetForegroundWindow()!=hwnd)return result;
        result.Printer=WindowsRouting.Route(target,token);result.Selected=true;
        result.Status="Windows preparado: "+target+". O Chrome usará esse destino ao abrir a prévia.";
        // Read-only verification. Do not open/close menus or submit the print.
        token.ThrowIfCancellationRequested();if(GetForegroundWindow()!=hwnd)return result;
        AutomationElement combo;string details;
        var preview=Preview(root,out combo,out details);
        result.Preview=preview!=null;
        if(preview!=null){
          string selected=SelectedPrinter(combo);
          result.Details+=" | Destino da prévia: "+(string.IsNullOrWhiteSpace(selected)?"carregando":selected);
          if(Eq(selected,target))result.Status="Destino confirmado no Chrome: "+target+".";
          else if(combo.Current.IsEnabled&&!string.IsNullOrWhiteSpace(selected))result.Status="Windows preparado para "+target+". A prévia já aberta ainda mostra "+selected+". Não a enviaremos automaticamente.";
        }
        return result;
      }catch(OperationCanceledException){return result;}
      catch(Exception e){result.Status="Modo Windows: "+e.Message;result.Selected=false;return result;}
    }
    public ChromeResult Diagnose(SmartConfig config,CancellationToken token){
      var result=new ChromeResult{Status="Aguardando a prévia de impressão do Chrome."};
      IntPtr hwnd=GetForegroundWindow();if(!ChromeWindow(hwnd))return result;
      result.Chrome=true;
      try{
        token.ThrowIfCancellationRequested();
        var root=AutomationElement.FromHandle(hwnd);
        string address=ChromeAddress(root),details;
        SmartRoute route=SmartRules.FocusModel(address);
        if(route==SmartRoute.Unknown&&(string.IsNullOrWhiteSpace(address)||address.StartsWith("chrome://print",StringComparison.OrdinalIgnoreCase)))route=DocumentModel(root);
        if(route==SmartRoute.Unknown)route=SmartRules.Classify(ChromeTitle(root,hwnd),address,config);
        AutomationElement combo;var preview=Preview(root,out combo,out details);
        result.Details="Tipo: "+route+" | "+details+" | Padrão Windows: "+WindowsRouting.Current();
        result.Preview=preview!=null;
        if(preview!=null){result.Printer=SelectedPrinter(combo);result.Status="Prévia detectada, sem alterar destino.";}
        else result.Status="Chrome encontrado, aguardando prévia.";
      }catch(Exception e){result.Status="Falha no diagnóstico: "+e.Message;}
      return result;
    }
  }
}
