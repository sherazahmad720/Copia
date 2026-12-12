// Copia Vault — background service worker.
// Talks to the Copia Mac app through the native-messaging host "com.copia.bridge".
// Passwords are fetched only on demand for a fill and are never stored by the extension.

const HOST = "com.copia.bridge";
const TIMEOUT_MS = 8000;

let port = null;
let seq = 0;
const pending = new Map();

function connect() {
  if (port) return port;
  try {
    port = chrome.runtime.connectNative(HOST);
  } catch (e) {
    port = null;
    return null;
  }
  port.onMessage.addListener((msg) => {
    const entry = pending.get(msg.id);
    if (!entry) return;
    pending.delete(msg.id);
    clearTimeout(entry.timer);
    entry.resolve(msg);
  });
  port.onDisconnect.addListener(() => {
    const err = chrome.runtime.lastError?.message || "disconnected";
    for (const [id, entry] of pending) {
      clearTimeout(entry.timer);
      entry.resolve({ id, ok: false, error: err.includes("not found") ? "host_missing" : "app_not_running" });
    }
    pending.clear();
    port = null;
  });
  return port;
}

function request(type, payload = {}) {
  return new Promise((resolve) => {
    const p = connect();
    if (!p) return resolve({ ok: false, error: "host_missing" });
    const id = `m${Date.now()}_${++seq}`;
    const timer = setTimeout(() => {
      pending.delete(id);
      resolve({ ok: false, error: "timeout" });
    }, TIMEOUT_MS);
    pending.set(id, { resolve, timer });
    try {
      p.postMessage({ id, type, ...payload });
    } catch (e) {
      clearTimeout(timer);
      pending.delete(id);
      port = null;
      resolve({ ok: false, error: "app_not_running" });
    }
  });
}

// ---- Pending "save login?" prompts (session-only, per tab) ----

async function setPendingSave(tabId, data) {
  await chrome.storage.session.set({ [`save_${tabId}`]: { ...data, at: Date.now() } });
  chrome.action.setBadgeText({ tabId, text: "+" });
  chrome.action.setBadgeBackgroundColor({ tabId, color: "#7C5CFF" });
}

async function getPendingSave(tabId) {
  const key = `save_${tabId}`;
  const out = await chrome.storage.session.get(key);
  const v = out[key];
  if (!v) return null;
  if (Date.now() - v.at > 5 * 60 * 1000) {
    await clearPendingSave(tabId);
    return null;
  }
  return v;
}

async function clearPendingSave(tabId) {
  await chrome.storage.session.remove(`save_${tabId}`);
  chrome.action.setBadgeText({ tabId, text: "" });
}

// ---- Fill ----
// Runs inside every frame of the page. Self-contained (no closures) because it is injected
// with chrome.scripting — this works even in tabs opened before the extension was installed.
function copiaFillInPage(cred) {
  const visible = (el) => {
    const r = el.getBoundingClientRect();
    const s = getComputedStyle(el);
    return r.width > 20 && r.height > 10 && s.visibility !== "hidden" && s.display !== "none" && !el.disabled && !el.readOnly;
  };
  const setValue = (el, value) => {
    el.focus();
    const setter = Object.getOwnPropertyDescriptor(Object.getPrototypeOf(el), "value")?.set;
    setter ? setter.call(el, value) : (el.value = value);
    el.dispatchEvent(new Event("input", { bubbles: true }));
    el.dispatchEvent(new Event("change", { bubbles: true }));
    el.dispatchEvent(new KeyboardEvent("keyup", { bubbles: true, key: "a" }));
    el.style.transition = "box-shadow .2s";
    el.style.boxShadow = "0 0 0 3px rgba(124,92,255,.55)";
    setTimeout(() => (el.style.boxShadow = ""), 900);
  };
  const inputs = [...document.querySelectorAll("input")].filter(visible);
  const pw = inputs.find((el) => el.type === "password");
  const isUserField = (el) => /^(text|email|tel|)$/i.test(el.type) &&
    /user|email|login|account|phone|mobile|identifier|id|name/i.test(`${el.name} ${el.id} ${el.autocomplete} ${el.placeholder} ${el.getAttribute("aria-label") || ""}`);
  let filled = false;
  if (pw) {
    const before = inputs.filter((el) => el !== pw && /^(text|email|tel|)$/i.test(el.type) &&
      (el.compareDocumentPosition(pw) & Node.DOCUMENT_POSITION_FOLLOWING));
    const user = [...before].reverse().find(isUserField) || before[before.length - 1];
    if (user && cred.username) setValue(user, cred.username);
    if (cred.password) { setValue(pw, cred.password); filled = true; }
  } else {
    // Username-first sign-ins (Google, Microsoft, Apple…)
    const user = inputs.find((el) => el.autocomplete === "username" || el.type === "email") || inputs.find(isUserField);
    if (user && cred.username) { setValue(user, cred.username); filled = true; }
  }
  const otp = inputs.find((el) => el.autocomplete === "one-time-code" ||
    /otp|totp|2fa|mfa|one.?time|verification.?code|security.?code/i.test(`${el.name} ${el.id} ${el.placeholder}`));
  if (otp && cred.totp && !otp.value) { setValue(otp, cred.totp); filled = true; }
  return filled;
}

async function fillTab(tabId, itemId) {
  const cred = await request("credential", { itemId });
  if (!cred.ok) return cred;
  try {
    const results = await chrome.scripting.executeScript({
      target: { tabId, allFrames: true },
      func: copiaFillInPage,
      args: [{ username: cred.username, password: cred.password, totp: cred.totp || null }]
    });
    const any = results.some((r) => r.result === true);
    return any ? { ok: true } : { ok: false, error: "no_fields" };
  } catch (e) {
    return { ok: false, error: "cannot_access_page", detail: String(e?.message || e) };
  }
}

// Fills a one-time code into a verification-code field — a single input or a row of
// one-digit boxes. Injected into every frame; self-contained.
function copiaFillCodeInPage(code) {
  const visible = (el) => {
    const r = el.getBoundingClientRect();
    const s = getComputedStyle(el);
    return r.width > 8 && r.height > 8 && s.visibility !== "hidden" && s.display !== "none" && !el.disabled && !el.readOnly;
  };
  const setValue = (el, value) => {
    el.focus();
    const setter = Object.getOwnPropertyDescriptor(Object.getPrototypeOf(el), "value")?.set;
    setter ? setter.call(el, value) : (el.value = value);
    el.dispatchEvent(new KeyboardEvent("keydown", { bubbles: true, key: value.slice(-1) }));
    el.dispatchEvent(new Event("input", { bubbles: true }));
    el.dispatchEvent(new KeyboardEvent("keyup", { bubbles: true, key: value.slice(-1) }));
    el.dispatchEvent(new Event("change", { bubbles: true }));
    el.style.transition = "box-shadow .2s";
    el.style.boxShadow = "0 0 0 3px rgba(124,92,255,.55)";
    setTimeout(() => (el.style.boxShadow = ""), 900);
  };
  const inputs = [...document.querySelectorAll("input")].filter((el) => visible(el) && /^(text|tel|number|password|)$/i.test(el.type));
  // 1. Split boxes: 4–8 consecutive one-character inputs
  const singles = inputs.filter((el) => el.maxLength === 1);
  if (singles.length >= 4) {
    const boxes = singles.slice(0, Math.min(code.length, singles.length));
    boxes.forEach((el, i) => setValue(el, code[i]));
    return true;
  }
  // 2. A single code field
  const hint = (el) => `${el.name} ${el.id} ${el.placeholder} ${el.getAttribute("aria-label") || ""} ${el.className}`;
  const field =
    inputs.find((el) => el.autocomplete === "one-time-code") ||
    inputs.find((el) => /otp|totp|2fa|mfa|one.?time|verification|verify|security.?code|auth.?code|passcode|\bcode\b|pin/i.test(hint(el)) && el.type !== "password") ||
    inputs.find((el) => el.inputMode === "numeric" && el.maxLength >= 6 && el.maxLength <= 8) ||
    (document.activeElement?.tagName === "INPUT" && visible(document.activeElement) ? document.activeElement : null);
  if (!field) return false;
  setValue(field, code);
  return true;
}

async function fillCode(tabId, itemId) {
  const r = await request("totp", { itemId });
  if (!r.ok) return r;
  try {
    const results = await chrome.scripting.executeScript({ target: { tabId, allFrames: true }, func: copiaFillCodeInPage, args: [r.code] });
    return results.some((x) => x.result === true) ? { ok: true, code: r.code } : { ok: false, error: "no_code_field", code: r.code };
  } catch (e) {
    return { ok: false, error: "cannot_access_page", code: r.code };
  }
}

async function fillBestCode(tab) {
  if (!tab?.url) return;
  const res = await request("codes", { url: tab.url });
  if (!res.ok) {
    if (res.error === "locked") await request("unlock");
    return;
  }
  if (res.items?.length) await fillCode(tab.id, res.items[0].id);
}

async function fillBest(tab) {
  if (!tab?.url) return;
  const res = await request("list", { url: tab.url });
  if (!res.ok) {
    if (res.error === "locked") await request("unlock");
    return;
  }
  if (res.items?.length) await fillTab(tab.id, res.items[0].id);
}

chrome.commands.onCommand.addListener(async (command) => {
  const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  if (command === "fill-login") fillBest(tab);
  if (command === "fill-2fa") fillBestCode(tab);
});

// ---- Messages from popup and content scripts ----

chrome.runtime.onMessage.addListener((msg, sender, sendResponse) => {
  (async () => {
    const tabId = msg.tabId ?? sender.tab?.id;
    switch (msg.kind) {
      case "request":
        sendResponse(await request(msg.type, msg.payload || {}));
        break;
      case "fill":
        sendResponse(await fillTab(tabId, msg.itemId));
        break;
      case "fillCode":
        sendResponse(await fillCode(tabId, msg.itemId));
        break;
      case "codes": {
        const url = msg.url || sender.tab?.url || "";
        sendResponse(await request("codes", msg.query ? { query: msg.query } : { url }));
        break;
      }
      case "matches": {
        const url = sender.tab?.url || msg.url;
        sendResponse(await request("list", { url }));
        break;
      }
      case "captured": {
        // A form with a password was submitted — decide whether to offer saving it.
        const url = sender.tab?.url || msg.url;
        const check = await request("check", { url, username: msg.username, password: msg.password });
        if (check.ok && check.status !== "same") {
          await setPendingSave(tabId, { url, username: msg.username, password: msg.password, title: msg.title, status: check.status });
        }
        sendResponse({ ok: true });
        break;
      }
      case "getPendingSave":
        sendResponse(await getPendingSave(tabId));
        break;
      case "savePending": {
        const p = await getPendingSave(tabId);
        if (!p) return sendResponse({ ok: false, error: "nothing_pending" });
        const r = await request("save", { url: p.url, username: p.username, password: p.password, title: p.title });
        if (r.ok) await clearPendingSave(tabId);
        sendResponse(r);
        break;
      }
      case "dismissPending":
        await clearPendingSave(tabId);
        sendResponse({ ok: true });
        break;
      default:
        sendResponse({ ok: false, error: "unknown" });
    }
  })();
  return true; // async response
});

chrome.tabs.onRemoved.addListener((tabId) => chrome.storage.session.remove(`save_${tabId}`));

// Load the inline button / save prompt into tabs that were already open when the extension was installed.
chrome.runtime.onInstalled.addListener(async () => {
  const tabs = await chrome.tabs.query({ url: ["http://*/*", "https://*/*"] });
  for (const t of tabs) {
    chrome.scripting.executeScript({ target: { tabId: t.id, allFrames: true }, files: ["content.js"] }).catch(() => {});
  }
});
