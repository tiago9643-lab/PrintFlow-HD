/* Only the category is sent to the installed native host. No URL/title leaves Chrome. */
const PrintFlowClassifier = (() => {
  const defaults = { a4Rules: "DANFE; NF-E; NFE; A4", thermalRules: "PIX; CUPOM FISCAL; NFC-E; NFCE" };
  const normalize = (s) => (s || "").normalize("NFD").replace(/\p{M}/gu, "").toUpperCase().replace(/[^\p{L}\p{N}]+/gu, " ").trim();
  function parse(address) {
    try {
      const url = new URL(address);
      if (!["https:", "http:"].includes(url.protocol) || url.username || url.password) return null;
      return url;
    } catch (_) { return null; }
  }
  function model(url) {
    if (!url || (url.hostname !== "focusnfe.com.br" && !url.hostname.endsWith(".focusnfe.com.br"))) return "unknown";
    const match = /\/(?:DANFEs?|DANFCes?)\/([0-9]{44})\.pdf$/i.exec(url.pathname);
    if (!match) return "unknown";
    const digits = match[1].slice(20,22);
    return digits === "55" ? "a4" : digits === "65" ? "thermal" : "unknown";
  }
  function matches(text, rules) {
    const normalized = " " + normalize(text) + " ";
    return String(rules || "").split(";").slice(0,32).map(normalize).some(n => n.length >= 2 && n.length <= 64 && normalized.includes(" " + n + " "));
  }
  function classify(address, title, config = defaults) {
    const url = parse(address);
    if (!url) return "unknown";
    const fiscal = model(url);
    if (fiscal !== "unknown") return fiscal;
    // Explicit receipt page used by web-based sales systems. Match the complete
    // final path segment, never arbitrary substrings or query parameters.
    // The filename identifies the receipt before the title/HTML arrives.
    if (/(?:^|\/)comprovante[-_]?pix\.html$/i.test(url.pathname)) return "thermal";
    // Only classify recognized document-style paths or PDFs by title, never
    // strings within general browsing pages or their query parameters.
    let path = "unknown";
    for (const segment of url.pathname.split("/")) {
      const n = normalize(segment);
      const candidate = ["PIX","COMPROVANTE PIX","CUPOM FISCAL","NFC E","NFCE"].includes(n) ? "thermal" :
        ["DANFE","NF E","NFE"].includes(n) ? "a4" : "unknown";
      if (candidate === "unknown") continue;
      if (path !== "unknown" && path !== candidate) return "unknown";
      path = candidate;
    }
    const isPdf = /\.pdf$/i.test(url.pathname);
    const a = matches(title, config.a4Rules), t = matches(title, config.thermalRules);
    const byTitle = a === t ? "unknown" : a ? "a4" : "thermal";
    // A print document is either an explicit path marker or PDF. Generic pages
    // may have the words Pix/DANFE somewhere in their title but aren't print jobs.
    if (!isPdf && path === "unknown") return "unknown";
    if (a && t) return "unknown";
    if (path !== "unknown" && byTitle !== "unknown" && path !== byTitle) return "unknown";
    return path !== "unknown" ? path : byTitle;
  }
  return { classify, defaults };
})();
if (typeof module !== "undefined") module.exports = PrintFlowClassifier;
