importScripts("classifier.js");
let port = null, config = PrintFlowClassifier.defaults, enabled = false;
let status = "Aguardando o PrintFlow HD", route = "unknown", sequence = 0, pending = false;
let lastWindow = null, navCandidate = null;
function badge(text, color) {
  chrome.action.setBadgeText({text});
  chrome.action.setBadgeBackgroundColor({color});
}
function connect() {
  if (port) return;
  try {
    const p = chrome.runtime.connectNative("com.printflow.hd.bridge");
    port = p;
    p.onMessage.addListener(msg => {
      if (p !== port) return;
      if (msg.type === "config") {
        const previouslyEnabled=enabled;
        enabled = msg.enabled === true;
        config = { a4Rules: msg.a4Rules || PrintFlowClassifier.defaults.a4Rules, thermalRules: msg.thermalRules || PrintFlowClassifier.defaults.thermalRules };
        if(!enabled||!previouslyEnabled)status = enabled ? "Conectado ao PrintFlow HD" : (msg.status || "Ative a impressão inteligente");
        if (!enabled) badge("OFF","#64748b");
        if (pending) {pending = false; scan();}
      } else {
        status = msg.status || "Resposta do PrintFlow";
        badge(msg.ok && msg.route==="a4"?"A4":msg.ok&&msg.route==="thermal"?"80":msg.ok?"":"!",msg.ok?"#166534":"#b45309");
      }
    });
    p.onDisconnect.addListener(() => {
      if (port !== p) return;
      port = null;enabled = false;
      status = "Sem conexão com o PrintFlow HD. Confira o programa e o instalador.";
      badge("!","#b45309");
      // Read lastError to avoid an unhandled warning; never display local paths.
      void chrome.runtime.lastError;
    });
    p.postMessage({type:"config"});
  } catch (_) { port=null;enabled=false;badge("!","#b45309"); }
}
function send(category) {
  route=category;
  if (!port) {pending=true;connect();return;}
  try {port.postMessage({type:"route",route:category});} catch (_) {port=null;enabled=false;}
}
async function scan(candidate = null) {
  const ticket = ++sequence;
  if (!port) {pending=true;connect();}
  try {
    const win = await chrome.windows.getLastFocused({populate:false});
    if (ticket !== sequence) return;
    if (!win || !win.focused) {
      // Print preview may be a modal Chrome window rather than a normal tab.
      // The native host verifies foreground ownership before restoring.
      send("idle"); return;
    }
    lastWindow=win.id;
    const [tab] = await chrome.tabs.query({active:true,windowId:win.id});
    if (ticket !== sequence) return;
    if (!tab) return;
    const candidateForTab = candidate && candidate.tabId === tab.id ? candidate : null;
    const url = candidateForTab ? candidateForTab.url : tab.pendingUrl || tab.url || "";
    if (url.startsWith("chrome://print")) return;
    const category = PrintFlowClassifier.classify(url, candidateForTab ? "" : tab.title, config);
    send(category);
  } catch (_) { /* Window closed during read: subsequent event will refresh. */ }
}
chrome.tabs.onActivated.addListener(()=>{navCandidate=null;scan();});
chrome.tabs.onUpdated.addListener((id,change,tab)=>{
  if (tab.active && (change.url || change.title || change.status)) {
    if(navCandidate && navCandidate.tabId===id && change.status==="complete")navCandidate=null;
    scan(navCandidate && navCandidate.tabId===id ? navCandidate : null);
  }
});
chrome.webNavigation.onBeforeNavigate.addListener(d=>{
  if(d.frameId!==0)return;
  // Detect the PDF navigation before Chrome has rendered the print document.
  navCandidate={tabId:d.tabId,url:d.url};scan(navCandidate);
},{url:[{schemes:["http","https"]}]});
chrome.webNavigation.onErrorOccurred.addListener(d=>{if(navCandidate&&navCandidate.tabId===d.tabId){navCandidate=null;scan();}});
chrome.tabs.onRemoved.addListener(id=>{if(navCandidate&&navCandidate.tabId===id)navCandidate=null;scan();});
chrome.windows.onFocusChanged.addListener(()=>{navCandidate=null;scan();});
chrome.runtime.onStartup.addListener(()=>{connect();scan();});
chrome.runtime.onInstalled.addListener(()=>{connect();scan();});
chrome.runtime.onMessage.addListener((msg,_,reply)=>{
  if(msg.type==="status"){connect();reply({status,route,enabled});}
  if(msg.type==="refresh"){connect();if(port)port.postMessage({type:"config"});scan();reply({ok:true});}
});
connect();scan();
// A connected native messaging port keeps the service worker alive; the timer
// refreshes config and recovers when the desktop program starts after Chrome.
setInterval(()=>{if(!port)connect();if(port){try{port.postMessage({type:"config"});}catch(_){port=null;}}scan(navCandidate);},3000);
