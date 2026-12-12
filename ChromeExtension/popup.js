// Copia Vault — toolbar popup.
const $ = (id) => document.getElementById(id);
if (!/Mac/i.test(navigator.platform)) {
  // Windows / Linux shortcut labels
  document.addEventListener("DOMContentLoaded", () => { const k = $("keys"); if (k) k.textContent = "Ctrl+Shift+L login · Alt+Shift+O 2FA code"; });
  const k = document.getElementById("keys"); if (k) k.textContent = "Ctrl+Shift+L login · Alt+Shift+O 2FA code";
}
let tab = null;
let searchTimer = null;

const call = (type, payload = {}) => chrome.runtime.sendMessage({ kind: "request", type, payload });

function toast(text) {
  const t = document.createElement("div");
  t.className = "toast";
  t.textContent = text;
  document.body.appendChild(t);
  setTimeout(() => t.remove(), 1600);
}

function setState(text, cls = "") {
  $("state").textContent = text;
  $("state").className = `state ${cls}`;
}

function showNotice(text, buttonText, onClick) {
  $("main").hidden = true;
  $("notice").hidden = false;
  $("noticeText").textContent = text;
  $("noticeBtn").hidden = !buttonText;
  $("noticeBtn").textContent = buttonText || "";
  $("noticeBtn").onclick = onClick || null;
}

async function init() {
  [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  try { $("host").textContent = tab?.url ? new URL(tab.url).hostname : ""; } catch { /* chrome:// pages */ }

  const status = await call("status");
  if (!status.ok) {
    if (status.error === "host_missing") {
      setState("Not connected", "warn");
      return showNotice("Copia isn't connected to this browser. Open Copia → Settings → Browser and click “Repair connection”.", null);
    }
    if (status.error === "disabled") {
      setState("Disabled", "warn");
      return showNotice("Browser access is turned off in Copia → Settings → Browser.", null);
    }
    setState("Not running", "warn");
    return showNotice("Copia isn't running.", "Open Copia", async () => {
      await call("launchApp");
      setState("Starting…");
      setTimeout(init, 1500);
    });
  }
  if (status.state === "missing") {
    setState("No vault", "warn");
    return showNotice("Create your vault in the Copia app first.", "Open Copia", async () => { await call("unlock"); window.close(); });
  }
  if (status.state === "locked") {
    setState("Locked", "warn");
    return showNotice("Your vault is locked.", status.biometrics ? "Unlock with Touch ID" : "Unlock in Copia", async () => {
      const r = await call("unlock");
      if (r.state === "unlocked") init(); else window.close();
    });
  }

  setState("Unlocked", "ok");
  $("notice").hidden = true;
  $("main").hidden = false;
  $("lock").hidden = false;
  await showPendingSave();
  await loadCodes();
  await loadForSite();
  $("q").focus();
}

async function showPendingSave() {
  const p = await chrome.runtime.sendMessage({ kind: "getPendingSave", tabId: tab?.id });
  if (!p) return ($("saveBanner").hidden = true);
  $("saveBanner").hidden = false;
  $("saveTitle").textContent = p.status === "changed" ? "Update saved password?" : "Save this login?";
  $("saveSub").textContent = `${p.username || "(no username)"} · ${new URL(p.url).hostname}`;
  $("saveYes").textContent = p.status === "changed" ? "Update" : "Save";
  $("saveYes").onclick = async () => {
    const r = await chrome.runtime.sendMessage({ kind: "savePending", tabId: tab.id });
    if (r?.ok) { toast("Saved to Copia"); $("saveBanner").hidden = true; loadForSite(); }
    else toast("Couldn't save");
  };
  $("saveNo").onclick = async () => {
    await chrome.runtime.sendMessage({ kind: "dismissPending", tabId: tab.id });
    $("saveBanner").hidden = true;
  };
}

// ---- 2FA codes (live) ----
let codeItems = [];
let codeTicker = null;
let codeQuery = "";

async function loadCodes(query = "") {
  codeQuery = query;
  const payload = query ? { query } : { url: tab?.url || "" };
  const r = await chrome.runtime.sendMessage({ kind: "codes", url: tab?.url, query: query || undefined });
  codeItems = r?.ok ? r.items : [];
  renderCodes();
  clearInterval(codeTicker);
  codeTicker = setInterval(tickCodes, 1000);
}

function renderCodes() {
  const wrap = $("codesWrap");
  wrap.hidden = codeItems.length === 0;
  $("codesTitle").textContent = codeQuery ? "2FA codes" : "2FA codes for this site";
  const list = $("codes");
  list.innerHTML = "";
  for (const item of codeItems) {
    const li = $("codeTpl").content.firstElementChild.cloneNode(true);
    li.dataset.id = item.id;
    li.querySelector(".av").textContent = (item.title || "?").charAt(0).toUpperCase();
    li.querySelector(".t").textContent = item.title;
    li.querySelector(".s").textContent = item.username || "";
    li.querySelector(".copy").onclick = async () => { await call("copy", { itemId: item.id, field: "totp" }); toast("Code copied"); };
    li.querySelector(".fill").onclick = async () => {
      const r = await chrome.runtime.sendMessage({ kind: "fillCode", itemId: item.id, tabId: tab.id });
      if (r?.ok) return window.close();
      if (r?.code) { await navigator.clipboard.writeText(r.code).catch(() => {}); toast("No code box found — copied instead"); }
      else toast("Couldn't fill");
    };
    list.appendChild(li);
  }
  paintCodes();
}

function paintCodes() {
  for (const item of codeItems) {
    const li = document.querySelector(`li.code-row[data-id="${item.id}"]`);
    if (!li) continue;
    const otp = li.querySelector(".otp");
    otp.textContent = item.code.length === 6 ? item.code.slice(0, 3) + " " + item.code.slice(3) : item.code;
    otp.classList.toggle("low", item.remaining <= 5);
    li.querySelector(".ring span").textContent = item.remaining;
    li.querySelector(".ring .fg").style.strokeDashoffset = String(94.25 * (1 - item.remaining / (item.period || 30)));
  }
}

function tickCodes() {
  let expired = false;
  for (const item of codeItems) {
    item.remaining -= 1;
    if (item.remaining <= 0) expired = true;
  }
  if (expired) loadCodes(codeQuery); else paintCodes();
}

async function loadForSite() {
  $("listTitle").textContent = "For this site";
  if (!tab?.url?.startsWith("http")) return render([], "Open a website to see its logins, or search above.");
  const r = await call("list", { url: tab.url });
  const host = new URL(tab.url).hostname.replace(/^www\./, "");
  render(r.ok ? r.items : [], r.ok ? `No logins saved for ${host} yet.` : "Couldn't load logins.");
  // Logins for other subdomains of the same domain (separate apps) — folded away, one click to show.
  const others = r.ok ? (r.others || []) : [];
  if (others.length) {
    const li = document.createElement("li");
    li.className = "more";
    li.style.cssText = "cursor:pointer;color:var(--muted);font-size:12px;justify-content:center";
    li.textContent = `More from ${r.site} (${others.length}) ▸`;
    li.onclick = () => { li.remove(); render(r.items.concat(others), ""); $("listTitle").textContent = `This site · and ${r.site}`; };
    $("list").appendChild(li);
    $("empty").hidden = r.items.length > 0;
  }
}

function render(items, emptyText) {
  const list = $("list");
  list.innerHTML = "";
  $("empty").hidden = items.length > 0;
  $("empty").textContent = emptyText;
  for (const item of items) {
    const li = $("rowTpl").content.firstElementChild.cloneNode(true);
    li.querySelector(".av").textContent = (item.title || "?").charAt(0).toUpperCase();
    li.querySelector(".t").textContent = item.title;
    li.querySelector(".s").textContent = item.username || item.url || "";
    li.querySelector(".user").onclick = async () => { await call("copy", { itemId: item.id, field: "username" }); toast("Username copied"); };
    li.querySelector(".pass").onclick = async () => { await call("copy", { itemId: item.id, field: "password" }); toast("Password copied · auto-clears"); };
    const totp = li.querySelector(".totp");
    totp.hidden = !item.hasTotp;
    totp.onclick = async () => { await call("copy", { itemId: item.id, field: "totp" }); toast("2FA code copied"); };
    li.querySelector(".fill").onclick = async () => {
      const r = await chrome.runtime.sendMessage({ kind: "fill", itemId: item.id, tabId: tab.id });
      if (r?.ok) return window.close();
      toast({
        no_fields: "No login fields on this page",
        cannot_access_page: "Chrome blocks extensions on this page",
        locked: "Vault is locked",
        app_not_running: "Copia isn't running"
      }[r?.error] || "Couldn't fill");
    };
    list.appendChild(li);
  }
}

$("q").addEventListener("input", () => {
  clearTimeout(searchTimer);
  searchTimer = setTimeout(async () => {
    const q = $("q").value.trim();
    loadCodes(q);
    if (!q) return loadForSite();
    $("listTitle").textContent = "Search results";
    const r = await call("search", { query: q });
    render(r.ok ? r.items : [], `Nothing matches “${q}”.`);
  }, 150);
});

$("lock").onclick = async () => { await call("lock"); init(); $("lock").hidden = true; };

async function generate() {
  const r = await call("generate");
  $("genOut").textContent = r.ok ? r.password : "—";
}
$("gen").addEventListener("toggle", () => { if ($("gen").open) generate(); });
$("genNew").onclick = generate;
$("genCopy").onclick = async () => {
  await navigator.clipboard.writeText($("genOut").textContent);
  toast("Copied");
};

init();
