// Copia Vault — content script: inline fill button, autofill, and "save login?" prompt.
(() => {
  if (window.__copiaLoaded) return;
  window.__copiaLoaded = true;

  const ICON = chrome.runtime.getURL("icons/icon32.png");
  const decorated = new WeakSet();
  let dropdown = null;

  // ---------- field detection ----------

  const isVisible = (el) => {
    const r = el.getBoundingClientRect();
    const s = getComputedStyle(el);
    return r.width > 30 && r.height > 12 && s.visibility !== "hidden" && s.display !== "none";
  };

  const passwordFields = () =>
    [...document.querySelectorAll('input[type="password"]')].filter((el) => !el.disabled && isVisible(el));

  function usernameFor(pw) {
    const scope = pw.form || document;
    const inputs = [...scope.querySelectorAll("input")].filter(
      (el) => isVisible(el) && /^(text|email|tel|)$/i.test(el.type) && !el.disabled
    );
    const before = inputs.filter((el) => el.compareDocumentPosition(pw) & Node.DOCUMENT_POSITION_FOLLOWING);
    const pick = (list) =>
      list.reverse().find((el) => /user|email|login|account|phone|mobile|id/i.test(`${el.name} ${el.id} ${el.autocomplete} ${el.placeholder}`)) ||
      list[0];
    return pick([...before]) || null;
  }

  const OTP_HINT = /otp|totp|2fa|mfa|one.?time|verification|verify|security.?code|auth.?code|passcode/i;
  const codeHint = (el) => `${el.name} ${el.id} ${el.placeholder} ${el.getAttribute("aria-label") || ""}`;

  function otpField() {
    return [...document.querySelectorAll("input")].find(
      (el) => isVisible(el) && el.type !== "password" && (el.autocomplete === "one-time-code" || OTP_HINT.test(codeHint(el)))
    );
  }

  /// Fields that should get the 2FA button: a code field, or the first of a row of one-digit boxes.
  function otpTargets() {
    const inputs = [...document.querySelectorAll("input")].filter((el) => isVisible(el) && /^(text|tel|number|)$/i.test(el.type));
    const singles = inputs.filter((el) => el.maxLength === 1);
    if (singles.length >= 4) return [singles[singles.length - 1]];
    return inputs.filter((el) => el.autocomplete === "one-time-code" || OTP_HINT.test(codeHint(el)) ||
      (el.inputMode === "numeric" && el.maxLength >= 6 && el.maxLength <= 8));
  }

  // ---------- filling ----------

  function setValue(el, value) {
    if (!el) return;
    el.focus();
    const proto = Object.getPrototypeOf(el);
    const setter = Object.getOwnPropertyDescriptor(proto, "value")?.set;
    setter ? setter.call(el, value) : (el.value = value);
    el.dispatchEvent(new Event("input", { bubbles: true }));
    el.dispatchEvent(new Event("change", { bubbles: true }));
    el.dispatchEvent(new KeyboardEvent("keyup", { bubbles: true, key: "a" }));
  }

  function fill({ username, password, totp }) {
    const pw = passwordFields()[0];
    if (pw) {
      const user = usernameFor(pw);
      if (user && username) setValue(user, username);
      if (password) setValue(pw, password);
      flash(pw);
    } else {
      // username-first flows (Google, Microsoft…): fill the focused / first text field
      const active = document.activeElement;
      const target = active && active.tagName === "INPUT" ? active
        : [...document.querySelectorAll('input[type="email"], input[type="text"]')].find(isVisible);
      if (target && username) { setValue(target, username); flash(target); }
    }
    const otp = otpField();
    if (otp && totp && !otp.value) setValue(otp, totp);
  }

  function flash(el) {
    const prev = el.style.boxShadow;
    el.style.transition = "box-shadow .2s";
    el.style.boxShadow = "0 0 0 3px rgba(124,92,255,.55)";
    setTimeout(() => (el.style.boxShadow = prev), 900);
  }

  chrome.runtime.onMessage.addListener((msg) => {
    if (msg.kind === "copia-fill") fill(msg);
  });

  // ---------- inline button + dropdown ----------

  function decorate(input, mode = "logins") {
    if (decorated.has(input)) return;
    decorated.add(input);
    const host = document.createElement("copia-inline");
    host.style.cssText = "position:absolute;z-index:2147483646;width:0;height:0;top:0;left:0;";
    const shadow = host.attachShadow({ mode: "closed" });
    shadow.innerHTML = `<style>
      button{all:unset;cursor:pointer;width:20px;height:20px;border-radius:5px;display:flex;align-items:center;justify-content:center;
        opacity:.85;transition:opacity .15s, transform .15s}
      button:hover{opacity:1;transform:scale(1.08)}
      img{width:18px;height:18px;border-radius:4px}
    </style><button title="${mode === "codes" ? "Fill 2FA code with Copia" : "Fill with Copia"}"><img src="${ICON}" alt=""></button>`;
    document.documentElement.appendChild(host);
    const place = () => {
      if (!input.isConnected || !isVisible(input)) { host.style.display = "none"; return; }
      host.style.display = "block";
      const r = input.getBoundingClientRect();
      host.style.top = `${window.scrollY + r.top + (r.height - 20) / 2}px`;
      host.style.left = `${window.scrollX + r.right - 26}px`;
    };
    place();
    const ro = new ResizeObserver(place);
    ro.observe(input);
    window.addEventListener("scroll", place, { passive: true, capture: true });
    window.addEventListener("resize", place, { passive: true });
    shadow.querySelector("button").addEventListener("mousedown", (e) => {
      e.preventDefault();
      e.stopPropagation();
      openDropdown(input, mode);
    });
  }

  function scan() {
    for (const pw of passwordFields()) {
      decorate(pw);
      const user = usernameFor(pw);
      if (user) decorate(user);
    }
    for (const f of otpTargets()) decorate(f, "codes");
  }

  async function openDropdown(anchor, mode = "logins") {
    closeDropdown();
    const host = document.createElement("copia-dropdown");
    host.style.cssText = "position:absolute;z-index:2147483647;top:0;left:0;";
    const shadow = host.attachShadow({ mode: "closed" });
    const r = anchor.getBoundingClientRect();
    host.style.top = `${window.scrollY + r.bottom + 6}px`;
    host.style.left = `${window.scrollX + Math.max(8, r.right - 300)}px`;
    shadow.innerHTML = `<style>
      .box{width:300px;font:13px -apple-system,BlinkMacSystemFont,sans-serif;background:#fff;color:#10222c;border:1px solid #cedbe1;
        border-radius:12px;box-shadow:0 12px 32px rgba(0,0,0,.18);overflow:hidden}
      @media (prefers-color-scheme: dark){.box{background:#172631;color:#eaf3f6;border-color:#2b404d}.sub{color:#bacbd3!important}.row:hover{background:#1f323f!important}.btn{background:#62cbdd!important;color:#06222a!important}}
      .head{display:flex;align-items:center;gap:8px;padding:10px 12px;font-weight:600;font-size:12px;opacity:.8}
      .head img{width:16px;height:16px;border-radius:4px}
      .row{display:flex;align-items:center;gap:10px;padding:8px 12px;cursor:pointer}
      .row:hover{background:#eaf1f4}
      .av{width:28px;height:28px;border-radius:7px;background:linear-gradient(135deg,#0d7480,#1c5796);color:#fff;display:flex;align-items:center;justify-content:center;font-weight:700}
      .t{font-weight:600}.sub{font-size:11.5px;color:#3e525c}
      .msg{padding:10px 12px 14px;font-size:12px}
      .btn{all:unset;cursor:pointer;background:#0b6478;color:#fff;border-radius:7px;padding:6px 12px;font-weight:600;font-size:12px;margin:0 12px 12px}
    </style><div class="box"><div class="head"><img src="${ICON}">Copia</div><div class="body"><div class="msg">Loading…</div></div></div>`;
    document.documentElement.appendChild(host);
    dropdown = host;
    const body = shadow.querySelector(".body");

    if (mode === "codes") return renderCodes(anchor, host, body);
    const res = await chrome.runtime.sendMessage({ kind: "matches", url: location.href });
    if (dropdown !== host) return;
    if (!res?.ok) {
      const text = {
        locked: "Your vault is locked.",
        app_not_running: "Copia isn't running.",
        host_missing: "Copia app isn't connected. Open Copia → Settings → Browser.",
        disabled: "Browser access is turned off in Copia."
      }[res?.error] || "Couldn't reach Copia.";
      body.innerHTML = `<div class="msg">${text}</div>`;
      if (res?.error === "locked" || res?.error === "app_not_running") {
        const b = document.createElement("button");
        b.className = "btn";
        b.textContent = res.error === "locked" ? "Unlock" : "Open Copia";
        b.onclick = async () => {
          await chrome.runtime.sendMessage({ kind: "request", type: res.error === "locked" ? "unlock" : "launchApp" });
          setTimeout(() => openDropdown(anchor, mode), 1200);
        };
        body.appendChild(b);
      }
      return;
    }
    const others = res.others || [];
    const hostOf = (u) => { try { return new URL(u.includes("://") ? u : "https://" + u).hostname.replace(/^www\./, ""); } catch { return u || ""; } };
    const addRow = (item, showHost) => {
      const row = document.createElement("div");
      row.className = "row";
      const av = document.createElement("div");
      av.className = "av";
      av.textContent = (item.title || "?").charAt(0).toUpperCase();
      const txt = document.createElement("div");
      const t = document.createElement("div"); t.className = "t"; t.textContent = item.title;
      const s = document.createElement("div"); s.className = "sub";
      s.textContent = (item.username || "(no username)") + (showHost ? " · " + hostOf(item.url) : "");
      txt.append(t, s);
      row.append(av, txt);
      row.addEventListener("mousedown", async (e) => {
        e.preventDefault();
        const r = await chrome.runtime.sendMessage({ kind: "fill", itemId: item.id });
        if (r?.ok) closeDropdown();
        else body.innerHTML = `<div class="msg">${r?.error === "locked" ? "Your vault is locked." : "Couldn't fill this form."}</div>`;
      });
      body.appendChild(row);
    };
    body.innerHTML = "";
    // Logins for this exact site first.
    for (const item of res.items.slice(0, 6)) addRow(item, false);
    if (!res.items.length) {
      const msg = document.createElement("div");
      msg.className = "msg";
      msg.textContent = `No login saved for ${location.hostname.replace(/^www\./, "")} yet. Sign in and Copia will offer to save it.`;
      body.appendChild(msg);
    }
    // Other subdomains of the same domain (separate apps) stay folded away.
    if (others.length) {
      const more = document.createElement("div");
      more.className = "row";
      more.style.cssText = "justify-content:space-between;font-size:12px;opacity:.8";
      more.textContent = `More from ${res.site || "this domain"} (${others.length}) ▸`;
      more.addEventListener("mousedown", (e) => {
        e.preventDefault();
        more.remove();
        for (const item of others.slice(0, 12)) addRow(item, true);
      });
      body.appendChild(more);
    }
  }

  async function renderCodes(anchor, host, body, query = "") {
    const res = await chrome.runtime.sendMessage({ kind: "codes", url: location.href, query });
    if (dropdown !== host) return;
    if (!res?.ok) {
      body.innerHTML = `<div class="msg">${res?.error === "locked" ? "Your vault is locked." : "Couldn't reach Copia."}</div>`;
      if (res?.error === "locked") {
        const b = document.createElement("button");
        b.className = "btn"; b.textContent = "Unlock";
        b.onclick = async () => { await chrome.runtime.sendMessage({ kind: "request", type: "unlock" }); setTimeout(() => openDropdown(anchor, "codes"), 1200); };
        body.appendChild(b);
      }
      return;
    }
    body.innerHTML = "";
    const search = document.createElement("input");
    search.placeholder = res.items.length ? "Search all 2FA codes" : `No code saved for ${location.hostname} — search all`;
    search.style.cssText = "all:unset;display:block;margin:0 12px 8px;padding:6px 8px;border:1px solid #cedbe1;border-radius:7px;font-size:12px;width:calc(100% - 42px)";
    search.value = query;
    search.addEventListener("keydown", (e) => e.stopPropagation());
    search.addEventListener("input", () => {
      clearTimeout(search._t);
      search._t = setTimeout(() => renderCodes(anchor, host, body, search.value.trim()), 200);
    });
    body.appendChild(search);
    for (const item of res.items.slice(0, 6)) {
      const row = document.createElement("div");
      row.className = "row";
      const av = document.createElement("div");
      av.className = "av";
      av.textContent = (item.title || "?").charAt(0).toUpperCase();
      const txt = document.createElement("div");
      txt.style.flex = "1";
      const t = document.createElement("div"); t.className = "t"; t.textContent = item.title;
      const s = document.createElement("div"); s.className = "sub"; s.textContent = item.username || "";
      txt.append(t, s);
      const code = document.createElement("div");
      code.style.cssText = "font:600 15px ui-monospace,Menlo,monospace;letter-spacing:1px";
      code.textContent = item.code.length === 6 ? item.code.slice(0, 3) + " " + item.code.slice(3) : item.code;
      const secs = document.createElement("div");
      secs.className = "sub"; secs.style.marginLeft = "6px"; secs.textContent = `${item.remaining}s`;
      row.append(av, txt, code, secs);
      row.addEventListener("mousedown", async (e) => {
        e.preventDefault();
        const r = await chrome.runtime.sendMessage({ kind: "fillCode", itemId: item.id });
        if (r?.ok) closeDropdown();
        else if (r?.code) {
          await navigator.clipboard.writeText(r.code).catch(() => {});
          body.innerHTML = `<div class="msg">Couldn't find the code box — code ${r.code} copied, paste it with ⌘V.</div>`;
        } else body.innerHTML = `<div class="msg">Couldn't fill the code.</div>`;
      });
      body.appendChild(row);
    }
    if (query) search.focus();
  }

  function closeDropdown() {
    dropdown?.remove();
    dropdown = null;
  }

  document.addEventListener("mousedown", (e) => {
    if (dropdown && !e.composedPath().includes(dropdown)) closeDropdown();
  }, true);
  document.addEventListener("keydown", (e) => { if (e.key === "Escape") closeDropdown(); }, true);

  // ---------- capture on submit ----------

  let lastCapture = 0;
  function capture(fromEl) {
    const pw = (fromEl?.form && fromEl.form.querySelector('input[type="password"]')) || passwordFields()[0];
    if (!pw || !pw.value || Date.now() - lastCapture < 1500) return;
    lastCapture = Date.now();
    const user = usernameFor(pw);
    chrome.runtime.sendMessage({
      kind: "captured",
      url: location.origin,
      username: user?.value || "",
      password: pw.value,
      title: document.title.split(/[|\-–—]/)[0].trim() || location.hostname
    }).catch(() => {});
  }

  document.addEventListener("submit", (e) => capture(e.target.querySelector?.('input[type="password"]')), true);
  document.addEventListener("click", (e) => {
    const btn = e.target.closest?.('button, input[type="submit"], [role="button"]');
    if (!btn) return;
    const label = `${btn.type} ${btn.textContent} ${btn.value} ${btn.id} ${btn.name}`.toLowerCase();
    if (btn.type === "submit" || /log ?in|sign ?in|sign ?up|register|continue|next|save|submit|create/.test(label)) {
      if (passwordFields().some((p) => p.value)) capture(btn);
    }
  }, true);
  document.addEventListener("keydown", (e) => {
    if (e.key === "Enter" && e.target?.type === "password") capture(e.target);
  }, true);

  // ---------- "save login?" bar (top frame only) ----------

  async function maybeShowSaveBar() {
    if (window.top !== window) return;
    const p = await chrome.runtime.sendMessage({ kind: "getPendingSave" }).catch(() => null);
    if (!p) return;
    const host = document.createElement("copia-save");
    host.style.cssText = "position:fixed;top:14px;right:14px;z-index:2147483647;";
    const shadow = host.attachShadow({ mode: "closed" });
    shadow.innerHTML = `<style>
      .bar{font:13px -apple-system,BlinkMacSystemFont,sans-serif;width:320px;background:#fff;color:#10222c;border:1px solid #cedbe1;border-radius:14px;
        box-shadow:0 16px 40px rgba(0,0,0,.2);padding:14px;animation:in .25s ease}
      @media (prefers-color-scheme: dark){.bar{background:#172631;color:#eaf3f6;border-color:#2b404d}.sub{color:#bacbd3!important}.ghost{color:#bacbd3!important}.save{background:#62cbdd!important;color:#06222a!important}}
      @keyframes in{from{transform:translateY(-8px);opacity:0}}
      .top{display:flex;gap:10px;align-items:center}.top img{width:28px;height:28px;border-radius:7px}
      .t{font-weight:700}.sub{color:#3e525c;font-size:12px;margin-top:2px;word-break:break-all}
      .acts{display:flex;justify-content:flex-end;gap:8px;margin-top:12px}
      button{all:unset;cursor:pointer;border-radius:8px;padding:7px 14px;font-weight:600;font-size:12.5px}
      .save{background:#0b6478;color:#fff}.ghost{color:#3e525c}
    </style>
    <div class="bar"><div class="top"><img src="${ICON}"><div>
      <div class="t"></div><div class="sub"></div></div></div>
      <div class="acts"><button class="ghost">Not now</button><button class="save">Save</button></div></div>`;
    shadow.querySelector(".t").textContent = p.status === "changed" ? "Update password in Copia?" : "Save login to Copia?";
    shadow.querySelector(".sub").textContent = `${p.username || "(no username)"} · ${new URL(p.url).hostname}`;
    shadow.querySelector(".save").textContent = p.status === "changed" ? "Update" : "Save";
    document.documentElement.appendChild(host);
    shadow.querySelector(".ghost").onclick = async () => { await chrome.runtime.sendMessage({ kind: "dismissPending" }); host.remove(); };
    shadow.querySelector(".save").onclick = async () => {
      const r = await chrome.runtime.sendMessage({ kind: "savePending" });
      if (r?.ok) { host.remove(); }
      else shadow.querySelector(".sub").textContent = r?.error === "locked" ? "Unlock Copia first, then click Save." : "Couldn't save — is Copia running?";
    };
    setTimeout(() => host.isConnected && host.remove(), 45000);
  }

  // ---------- boot ----------

  scan();
  maybeShowSaveBar();
  let scanTimer = null;
  new MutationObserver(() => {
    clearTimeout(scanTimer);
    scanTimer = setTimeout(scan, 400);
  }).observe(document.documentElement, { childList: true, subtree: true });
})();
