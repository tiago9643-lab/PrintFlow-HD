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
      return byModel!=SmartRoute.Unknown?byModel:Classify(title,config);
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
  // A single attempt per open preview, regardless of changing UIA runtime IDs,
  // changing titles or a temporarily disabled/re-rendered destination control.
  sealed class PreviewAttemptGate {
    sealed class State { public bool Attempted;public DateTime MissingSince,LastAttempt,LastSeen;public int Misses; }
    readonly Dictionary<IntPtr,State> windows=new Dictionary<IntPtr,State>();
    State Get(IntPtr hwnd,DateTime now){
      State state;
      if(!windows.TryGetValue(hwnd,out state)){
        if(windows.Count>=32)windows.Remove(windows.OrderBy(x=>x.Value.LastSeen).First().Key);
        windows[hwnd]=state=new State();
      }
      state.LastSeen=now;return state;
    }
    public void Seen(IntPtr hwnd,DateTime now){var s=Get(hwnd,now);s.Misses=0;s.MissingSince=DateTime.MinValue;}
    public void Missing(IntPtr hwnd,DateTime now){
      var s=Get(hwnd,now);
      if(s.Misses==0)s.MissingSince=now;
      s.Misses++;
      // A disappearing control during rendering does not create a new session.
      if(s.Misses>=3&&now-s.MissingSince>=TimeSpan.FromSeconds(3)&&now-s.LastAttempt>=TimeSpan.FromSeconds(6))s.Attempted=false;
    }
    public bool TryBegin(IntPtr hwnd,DateTime now,bool manual){
      var s=Get(hwnd,now);
      if(s.Attempted&&!manual)return false;
      if(s.LastAttempt!=DateTime.MinValue&&now-s.LastAttempt<TimeSpan.FromSeconds(2))return false;
      s.Attempted=true;s.LastAttempt=now;return true;
    }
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
    [DllImport("user32.dll",SetLastError=true)] public static extern bool RegisterHotKey(IntPtr window,int id,uint modifiers,uint key);
    [DllImport("user32.dll",SetLastError=true)] public static extern bool UnregisterHotKey(IntPtr window,int id);
    readonly PreviewAttemptGate attempts=new PreviewAttemptGate();
    [StructLayout(LayoutKind.Sequential)] struct CursorPoint { public int X,Y; }
    [StructLayout(LayoutKind.Sequential)] struct MouseInput { public int dx,dy;public uint data,flags,time;public UIntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct Input { public uint type;public MouseInput mouse; }
    [DllImport("user32.dll",SetLastError=true)] static extern bool GetPhysicalCursorPos(out CursorPoint point);
    [DllImport("user32.dll",SetLastError=true)] static extern bool SetPhysicalCursorPos(int x,int y);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll",SetLastError=true)] static extern uint SendInput(uint count,Input[] inputs,int size);
    static bool UserMouseDown(){return (GetAsyncKeyState(1)&0x8000)!=0||(GetAsyncKeyState(2)&0x8000)!=0||(GetAsyncKeyState(4)&0x8000)!=0;}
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
    static AutomationElement FindOption(AutomationElement parent,string target,bool visibleOnly){
      var candidates=parent.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.NameProperty,target,PropertyConditionFlags.IgnoreCase));
      AutomationElement found=null;
      foreach(AutomationElement e in candidates){
        var ct=e.Current.ControlType;
        if(!e.Current.IsEnabled||!(ct==ControlType.ListItem||ct==ControlType.MenuItem||ct==ControlType.DataItem||ct==ControlType.RadioButton))continue;
        if(visibleOnly&&!IsVisible(e))continue;
        if(found!=null)return null;found=e;
      }
      return found;
    }
    static bool IsWithin(AutomationElement e,AutomationElement parent){
      for(int i=0;i<12&&e!=null;i++){
        if(e.Equals(parent))return true;
        e=TreeWalker.RawViewWalker.GetParent(e);
      }
      return false;
    }
    static bool Expanded(AutomationElement combo){
      object p;
      return combo!=null&&combo.TryGetCurrentPattern(ExpandCollapsePattern.Pattern,out p)&&((ExpandCollapsePattern)p).Current.ExpandCollapseState==ExpandCollapseState.Expanded;
    }
    static bool MayStillBePreview(AutomationElement root){
      var docs=root.FindAll(TreeScope.Descendants,new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Document),new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Pane)));
      foreach(AutomationElement e in docs)if(IsVisible(e)&&PreviewDocument(e))return true;
      return VisibleOne(root,PrintButton)!=null&&VisibleOne(root,CancelButton)!=null;
    }
    // The HTML select dropdown may highlight via UIA Select without committing
    // the change. Prefer a real click on its exact visible menu option, but ONLY
    // if the option is hit-tested by accessibility and is outside Print/Cancel.
    // No clicks on fixed screen coordinates, no Enter and no print invocation.
    static bool ClickOption(AutomationElement option,AutomationElement preview,AutomationElement combo,string target,IntPtr hwnd,CancellationToken token){
      if(GetForegroundWindow()!=hwnd||UserMouseDown()||!Expanded(combo)||!IsVisible(option)||!Eq(option.Current.Name,target))return false;
      System.Windows.Point p;
      if(!option.TryGetClickablePoint(out p)||double.IsNaN(p.X)||double.IsNaN(p.Y))return false;
      if(!option.Current.BoundingRectangle.Contains(p))return false;
      var print=VisibleOne(preview,PrintButton);var cancel=VisibleOne(preview,CancelButton);
      if(print==null||cancel==null||print.Current.BoundingRectangle.Contains(p)||cancel.Current.BoundingRectangle.Contains(p))return false;
      if(!IsWithin(AutomationElement.FromPoint(p),option))return false;
      CursorPoint before,at;
      if(!GetPhysicalCursorPos(out before))return false;
      int x=(int)Math.Round(p.X),y=(int)Math.Round(p.Y);
      if(!SetPhysicalCursorPos(x,y))return false;
      try{
        token.ThrowIfCancellationRequested();
        if(GetForegroundWindow()!=hwnd||UserMouseDown()||!Expanded(combo)||!option.Current.BoundingRectangle.Contains(new System.Windows.Point(x,y))||!IsWithin(AutomationElement.FromPoint(new System.Windows.Point(x,y)),option))return false;
        if(!GetPhysicalCursorPos(out at)||at.X!=x||at.Y!=y)return false;
        var currentPrint=VisibleOne(preview,PrintButton);var currentCancel=VisibleOne(preview,CancelButton);
        var point=new System.Windows.Point(x,y);
        if(currentPrint==null||currentCancel==null||currentPrint.Current.BoundingRectangle.Contains(point)||currentCancel.Current.BoundingRectangle.Contains(point)||GetForegroundWindow()!=hwnd)return false;
        var events=new[]{new Input{type=0,mouse=new MouseInput{flags=0x0002}},new Input{type=0,mouse=new MouseInput{flags=0x0004}}};
        uint sent=SendInput((uint)events.Length,events,Marshal.SizeOf(typeof(Input)));
        // Ensure no stuck mouse button if Windows accepted only the first event.
        if(sent==1)SendInput(1,new[]{events[1]},Marshal.SizeOf(typeof(Input)));
        if(sent!=0){Thread.Sleep(100);return true;}
        return false;
      }finally{
        // Respect cursor movement by the user while the operation is in progress.
        if(GetPhysicalCursorPos(out at)&&at.X==x&&at.Y==y)SetPhysicalCursorPos(before.X,before.Y);
      }
    }
    static string SelectOption(AutomationElement option,AutomationElement preview,AutomationElement combo,string target,IntPtr hwnd,CancellationToken token){
      if(!IsVisible(option)||!Eq(option.Current.Name,target))return "";
      if(ClickOption(option,preview,combo,target,hwnd,token))return "clique validado";
      token.ThrowIfCancellationRequested();if(GetForegroundWindow()!=hwnd||UserMouseDown())return "";
      object p;
      if(option.TryGetCurrentPattern(InvokePattern.Pattern,out p)){((InvokePattern)p).Invoke();return "acionamento acessível";}
      if(option.TryGetCurrentPattern(SelectionItemPattern.Pattern,out p)){((SelectionItemPattern)p).Select();return "seleção acessível";}
      return "";
    }
    static bool ConfirmDestination(IntPtr hwnd,string target,CancellationToken token,out string actual){
      actual="";int stable=0;
      // Wait for Chrome to close the menu and finish updating the preview.
      for(int tryNo=0;tryNo<12;tryNo++){
        token.ThrowIfCancellationRequested();if(GetForegroundWindow()!=hwnd)return false;
        Thread.Sleep(300);
        token.ThrowIfCancellationRequested();if(GetForegroundWindow()!=hwnd)return false;
        try{
          AutomationElement fresh;string ignored;
          var p=Preview(AutomationElement.FromHandle(hwnd),out fresh,out ignored);
          if(p==null||!fresh.Current.IsEnabled||Expanded(fresh)){stable=0;continue;}
          actual=SelectedPrinter(fresh);
          if(Eq(actual,target)){if(++stable>=3)return true;}else stable=0;
        }catch(ElementNotAvailableException){stable=0;}catch(InvalidOperationException){stable=0;}
      }
      return false;
    }
    public ChromeResult Scan(SmartConfig config,SmartRoute requested,IntPtr requestedWindow,bool capture,CancellationToken token){
      var result=new ChromeResult{Status="Aguardando a prévia de impressão do Chrome."};
      IntPtr hwnd=GetForegroundWindow();
      if(!ChromeWindow(hwnd)){
        // Preserve the handled preview when the user briefly switches windows.
        return result;
      }
      if(requested!=SmartRoute.Unknown&&requestedWindow!=hwnd)return new ChromeResult{Status="Atalho cancelado: a janela do Chrome mudou."};
      result.Chrome=true;
      try{
        token.ThrowIfCancellationRequested();
        var root=AutomationElement.FromHandle(hwnd);AutomationElement combo;
        string details,address=ChromeAddress(root);
        SmartRoute model=SmartRules.FocusModel(address);
        if(model==SmartRoute.Unknown&&(string.IsNullOrWhiteSpace(address)||address.StartsWith("chrome://print",StringComparison.OrdinalIgnoreCase)))model=DocumentModel(root);
        string source=model==SmartRoute.A4?"Focus NF-e modelo 55 (A4)":model==SmartRoute.Thermal?"Focus NFC-e modelo 65 (térmica)":"Sem modelo fiscal reconhecido na barra de endereço.";
        var preview=Preview(root,out combo,out details);
        result.Details=source+" | "+details;
        if(preview==null){
          if(MayStillBePreview(root))attempts.Seen(hwnd,DateTime.UtcNow);
          else attempts.Missing(hwnd,DateTime.UtcNow);
          result.Status="Chrome encontrado, aguardando a prévia de impressão.";return result;
        }
        attempts.Seen(hwnd,DateTime.UtcNow);
        result.Preview=true;string title=ChromeTitle(root,hwnd);
        SmartRoute route=requested!=SmartRoute.Unknown?requested:model!=SmartRoute.Unknown?model:SmartRules.Classify(title,config);
        result.Printer=SelectedPrinter(combo);
        if(capture){result.Status="Prévia detectada. Tipo: "+route+".";return result;}
        if(!combo.Current.IsEnabled){result.Status="Prévia carregando; aguardando o seletor Destino.";return result;}
        if(route==SmartRoute.Unknown){result.Status="Tipo não identificado ou ambíguo. Use o destino manual ou Ctrl+Alt+F9/F10.";return result;}
        string target=route==SmartRoute.A4?config.A4:config.Thermal;
        if(string.IsNullOrWhiteSpace(target)){result.Status="Configure a impressora antes.";return result;}
        if(!attempts.TryBegin(hwnd,DateTime.UtcNow,requested!=SmartRoute.Unknown)){
          result.Status="Prévia já analisada. Confira o destino e clique Imprimir no Chrome.";return result;
        }
        if(Eq(result.Printer,target)&&!Expanded(combo)){result.Selected=true;result.Status="Destino correto: "+target+". Confira e imprima.";return result;}
        if(!System.Drawing.Printing.PrinterSettings.InstalledPrinters.Cast<string>().Any(p=>Eq(p,target))){result.Status="Fila configurada não encontrada. Atualize as impressoras.";return result;}
        token.ThrowIfCancellationRequested();if(GetForegroundWindow()!=hwnd)return result;
        object expand;bool opened=false,actionSent=false;
        try{
          if(!Expanded(combo)&&combo.TryGetCurrentPattern(ExpandCollapsePattern.Pattern,out expand)){
            var exp=(ExpandCollapsePattern)expand;
            if(exp.Current.ExpandCollapseState==ExpandCollapseState.Collapsed&&!UserMouseDown()){
              token.ThrowIfCancellationRequested();exp.Expand();opened=true;
            }
          }
          AutomationElement option=null;
          for(int i=0;i<5&&option==null;i++){
            token.ThrowIfCancellationRequested();if(GetForegroundWindow()!=hwnd)return result;
            Thread.Sleep(160);
            option=FindOption(combo,target,true);
            if(option==null&&Expanded(combo))option=FindOption(preview,target,true);
          }
          if(option==null){result.Status="Destino não aparece entre as impressoras recentes. Selecione '"+target+"' uma vez no Chrome.";return result;}
          token.ThrowIfCancellationRequested();
          if(GetForegroundWindow()!=hwnd)return result;
          string method=SelectOption(option,preview,combo,target,hwnd,token);
          if(method==""){result.Status="O Chrome não expôs uma opção selecionável. Use o destino manual.";return result;}
          actionSent=true;
          string actual;
          if(ConfirmDestination(hwnd,target,token,out actual)){
            result.Selected=true;result.Printer=target;result.Status="Selecionado: "+target+" ("+method+"). Confira e clique Imprimir.";return result;
          }
          result.Printer=actual;result.Status="O Chrome não manteve o destino ("+method+"). Destino atual: "+(string.IsNullOrWhiteSpace(actual)?"não confirmado":actual)+". Sem repetição automática; use o atalho ou selecione manualmente.";
          return result;
        }finally{
          // Never collapse after sending a selection, as it may cancel the
          // native HTML menu's highlighted choice before Chrome commits.
          if(opened&&!actionSent&&GetForegroundWindow()==hwnd){try{object exp;if(combo.TryGetCurrentPattern(ExpandCollapsePattern.Pattern,out exp)){var pattern=(ExpandCollapsePattern)exp;if(pattern.Current.ExpandCollapseState==ExpandCollapseState.Expanded)pattern.Collapse();}}catch{}}
        }
      }catch(OperationCanceledException){return result;}
      catch(Exception){result.Status="Não foi possível interagir com a prévia. Confira a impressora manualmente.";return result;}
    }
  }
}
