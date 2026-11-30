// Página "Macros da comunidade": lista as Issues do GitHub com as etiquetas "macro" + "aprovada".
// Segurança: tudo o que vem das Issues é texto de outras pessoas — sempre textContent, nunca innerHTML.
(function () {
  "use strict";
  const REPO = "PauloHenriqueXD/HiddenApp";
  const API = "https://api.github.com/repos/" + REPO + "/issues?labels=macro,aprovada&state=open&per_page=100";
  const CACHE_KEY = "hiddenapp-macros-v1";
  const CACHE_MS = 10 * 60 * 1000; // o GitHub limita a 60 consultas por hora sem login

  const pt = {
    loading: "Carregando macros…",
    empty: "Nenhuma macro aprovada ainda. Que tal ser a primeira pessoa a compartilhar?",
    noMatch: "Nenhuma macro encontrada com essa busca.",
    error: "Não foi possível carregar as macros agora. Tente de novo em alguns minutos.",
    rate: "O GitHub limitou as consultas deste computador por um tempo. Tente de novo daqui a pouco.",
    steps: n => n === 1 ? "1 passo" : n + " passos",
    real: "Modo real", background: "Segundo plano",
    clicks: n => n + (n === 1 ? " clique" : " cliques"),
    keys: n => n + (n === 1 ? " tecla" : " teclas"),
    texts: n => n + (n === 1 ? " texto" : " textos"),
    trigger: "com gatilho",
    program: "Programa",
    by: "por",
    download: "Baixar macro",
    discuss: "Ver no GitHub",
    likes: n => n === 1 ? "1 curtida" : n + " curtidas",
    count: n => n === 1 ? "1 macro" : n + " macros",
    locale: "pt-BR",
  };
  const en = {
    loading: "Loading macros…",
    empty: "No approved macros yet. How about being the first to share one?",
    noMatch: "No macros match this search.",
    error: "Couldn't load the macros right now. Try again in a few minutes.",
    rate: "GitHub limited the requests from this computer for a while. Try again shortly.",
    steps: n => n === 1 ? "1 step" : n + " steps",
    real: "Real mode", background: "Background",
    clicks: n => n + (n === 1 ? " click" : " clicks"),
    keys: n => n + (n === 1 ? " key" : " keys"),
    texts: n => n + (n === 1 ? " text" : " texts"),
    trigger: "with trigger",
    program: "Program",
    by: "by",
    download: "Download macro",
    discuss: "View on GitHub",
    likes: n => n === 1 ? "1 like" : n + " likes",
    count: n => n === 1 ? "1 macro" : n + " macros",
    locale: "en-US",
  };
  const t = document.documentElement.lang.startsWith("pt") ? pt : en;

  const list = document.getElementById("macro-list");
  const status = document.getElementById("macro-status");
  const search = document.getElementById("macro-search");
  const sort = document.getElementById("macro-sort");
  let macros = [];

  function el(tag, cls, text) {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (text != null) e.textContent = text;
    return e;
  }

  // Corpo da Issue (formulário): seções "### Título" seguidas do valor
  function sections(body) {
    const out = {};
    (body || "").replace(/\r/g, "").split(/^### /m).slice(1).forEach(part => {
      const nl = part.indexOf("\n");
      const title = (nl < 0 ? part : part.slice(0, nl)).trim().toLowerCase();
      let value = nl < 0 ? "" : part.slice(nl + 1).trim();
      if (value === "_No response_") value = "";
      out[title] = value;
    });
    const find = prefix => { for (const k in out) if (k.startsWith(prefix)) return out[k]; return ""; };
    return {
      name: find("nome da macro"),
      game: find("jogo ou programa"),
      description: find("o que ela faz"),
      content: find("conteúdo da macro"),
    };
  }

  // Aceita o arquivo completo, uma lista de macros ou uma macro só
  function parseMacroFile(text) {
    text = text.replace(/^```[a-z]*\s*/i, "").replace(/```\s*$/, "").trim();
    let data;
    try { data = JSON.parse(text); } catch { return null; }
    let items = null;
    if (data && data.Formato === "HiddenApp.Macro" && Array.isArray(data.Macros)) items = data.Macros;
    else if (Array.isArray(data)) items = data;
    else if (data && Array.isArray(data.Steps)) items = [data];
    if (!items || items.length === 0 || !items.every(m => m && typeof m === "object" && Array.isArray(m.Steps))) return null;
    return { Formato: "HiddenApp.Macro", Versao: Number(data && data.Versao) || 3, Macros: items };
  }

  function summarize(file) {
    let clicks = 0, keys = 0, texts = 0, steps = 0, real = false, trigger = false, program = "";
    file.Macros.forEach(m => {
      (m.Steps || []).forEach(s => {
        steps++;
        const kind = String(s.Kind || "Clique");
        if (kind === "Tecla" || kind === "1") keys++;
        else if (kind === "Texto" || kind === "2") texts++;
        else clicks++;
      });
      if (String(m.Mode) === "Real") real = true;
      if (m.TriggerEnabled) trigger = true;
      if (!program && typeof m.TargetExe === "string") program = m.TargetExe.split(/[\\/]/).pop();
    });
    return { clicks, keys, texts, steps, real, trigger, program };
  }

  function toMacro(issue) {
    if (issue.pull_request) return null;
    const s = sections(issue.body);
    const file = parseMacroFile(s.content);
    if (!file) return null;
    const name = s.name || issue.title.replace(/^\[macro\]\s*/i, "") || file.Macros[0].Name || "Macro";
    return {
      name: name.slice(0, 120),
      game: s.game.slice(0, 80),
      description: s.description.slice(0, 2000),
      file,
      info: summarize(file),
      url: /^https:\/\/github\.com\//.test(issue.html_url) ? issue.html_url : "https://github.com/" + REPO + "/issues",
      user: issue.user ? issue.user.login : "",
      avatar: issue.user && /^https:\/\/avatars\.githubusercontent\.com\//.test(issue.user.avatar_url) ? issue.user.avatar_url : "",
      date: new Date(issue.created_at),
      likes: issue.reactions ? (issue.reactions["+1"] || 0) + (issue.reactions.heart || 0) : 0,
    };
  }

  function download(m) {
    const blob = new Blob([JSON.stringify(m.file, null, 2)], { type: "application/json" });
    const a = document.createElement("a");
    a.href = URL.createObjectURL(blob);
    a.download = (m.name.replace(/[\\/:*?"<>|]+/g, "_").trim() || "macro") + ".hiddenmacro";
    document.body.appendChild(a);
    a.click();
    setTimeout(() => { URL.revokeObjectURL(a.href); a.remove(); }, 1000);
  }

  function card(m) {
    const c = el("article", "card macro");
    const head = el("div", "macro-head");
    head.appendChild(el("h3", null, m.name));
    if (m.game) head.appendChild(el("span", "tag", m.game));
    c.appendChild(head);
    if (m.description) c.appendChild(el("p", "macro-desc", m.description));

    const facts = el("div", "facts");
    const i = m.info;
    const parts = [t.steps(i.steps)];
    if (i.clicks) parts.push(t.clicks(i.clicks));
    if (i.keys) parts.push(t.keys(i.keys));
    if (i.texts) parts.push(t.texts(i.texts));
    parts.push(i.real ? t.real : t.background);
    if (i.trigger) parts.push(t.trigger);
    if (i.program) parts.push(t.program + ": " + i.program);
    parts.forEach(p => facts.appendChild(el("span", null, p)));
    c.appendChild(facts);

    const foot = el("div", "macro-foot");
    const who = el("div", "who");
    if (m.avatar) {
      const img = el("img");
      img.src = m.avatar + (m.avatar.includes("?") ? "&" : "?") + "s=48";
      img.alt = "";
      img.loading = "lazy";
      who.appendChild(img);
    }
    who.appendChild(el("span", null, t.by + " " + m.user + " · " + m.date.toLocaleDateString(t.locale) +
      (m.likes ? " · 👍 " + t.likes(m.likes) : "")));
    foot.appendChild(who);
    const actions = el("div", "macro-actions");
    const dl = el("button", "btn btn-primary small", t.download);
    dl.type = "button";
    dl.addEventListener("click", () => download(m));
    const gh = el("a", "btn btn-secondary small", t.discuss);
    gh.href = m.url;
    gh.rel = "noopener";
    actions.append(dl, gh);
    foot.appendChild(actions);
    c.appendChild(foot);
    return c;
  }

  function render() {
    const q = (search.value || "").trim().toLowerCase();
    let shown = macros.filter(m => !q || (m.name + " " + m.game + " " + m.description + " " + m.user).toLowerCase().includes(q));
    shown = shown.slice().sort(sort.value === "new" ? (a, b) => b.date - a.date : (a, b) => b.likes - a.likes || b.date - a.date);
    list.replaceChildren(...shown.map(card));
    status.textContent = macros.length === 0 ? t.empty : shown.length === 0 ? t.noMatch : t.count(shown.length);
  }

  function load() {
    status.textContent = t.loading;
    try {
      const cached = JSON.parse(sessionStorage.getItem(CACHE_KEY) || "null");
      if (cached && Date.now() - cached.at < CACHE_MS) return Promise.resolve(cached.issues);
    } catch { /* sem cache */ }
    return fetch(API, { headers: { Accept: "application/vnd.github+json" } }).then(r => {
      if (r.status === 403 || r.status === 429) throw new Error("rate");
      if (!r.ok) throw new Error("http");
      return r.json();
    }).then(issues => {
      try { sessionStorage.setItem(CACHE_KEY, JSON.stringify({ at: Date.now(), issues })); } catch { /* cheio */ }
      return issues;
    });
  }

  load().then(issues => {
    macros = (Array.isArray(issues) ? issues : []).map(toMacro).filter(Boolean);
    render();
  }).catch(e => { status.textContent = e && e.message === "rate" ? t.rate : t.error; });

  search.addEventListener("input", render);
  sort.addEventListener("change", render);
})();
