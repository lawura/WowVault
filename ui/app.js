"use strict";
// WoW Vault UI. The app (WebWindow.cs) sends {type:"state"|"op"|"alert"|"toast"} messages;
// the page sends {cmd: ...} commands back.

const $ = (id) => document.getElementById(id);
const host = window.chrome && window.chrome.webview;
const send = (cmd, extra) => host && host.postMessage(Object.assign({ cmd }, extra || {}));

let state = null;
let busy = false;
let filter = "all";
const selected = new Set();

const ICONS = {
  folder: '<svg viewBox="0 0 24 24"><path d="M3.5 7.5a2 2 0 0 1 2-2h4l2 2h7a2 2 0 0 1 2 2v7.5a2 2 0 0 1-2 2h-13a2 2 0 0 1-2-2Z"/></svg>',
  trash: '<svg viewBox="0 0 24 24"><path d="M4.5 7h15M9.5 7V4.8h5V7M6.5 7l1 12.2h9l1-12.2M10.3 10.5v5.5M13.7 10.5v5.5"/></svg>',
};

// ---------------------------------------------------------------- helpers

function esc(s) {
  return String(s == null ? "" : s).replace(/[&<>"']/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
}

function parseDate(iso) { return iso ? new Date(iso) : null; }

function fmtDate(d) {
  return d.toLocaleString("en-GB", { day: "numeric", month: "short", year: "numeric", hour: "2-digit", minute: "2-digit" });
}

function rel(d) {
  const sec = Math.round((d - Date.now()) / 1000);
  const abs = Math.abs(sec);
  const units = [["year", 31536000], ["month", 2592000], ["week", 604800], ["day", 86400], ["hour", 3600], ["minute", 60]];
  if (abs < 60) return sec <= 0 ? "just now" : "in a moment";
  for (const [name, size] of units) {
    if (abs >= size) {
      const n = Math.floor(abs / size);
      const text = n + " " + name + (n === 1 ? "" : "s");
      return sec < 0 ? text + " ago" : "in " + text;
    }
  }
  return "";
}

function contentTags(content) {
  if (content === "Both") return '<span class="tag">WTF</span><span class="tag">INTERFACE</span>';
  return '<span class="tag">' + (content === "WTF" ? "WTF" : "INTERFACE") + "</span>";
}

function describe(content) { return content === "Both" ? "WTF + Interface" : content; }

// ---------------------------------------------------------------- dialog & toast

let dialogResolve = null;

function dialog({ title, html, ok = "OK", cancel = "Cancel", danger = false }) {
  $("dlgTitle").textContent = title;
  $("dlgText").innerHTML = html;
  const okBtn = $("dlgOk");
  okBtn.textContent = ok;
  okBtn.className = "btn " + (danger ? "danger" : "primary");
  $("dlgCancel").hidden = !cancel;
  if (cancel) $("dlgCancel").textContent = cancel;
  $("overlay").hidden = false;
  setTimeout(() => (cancel ? $("dlgCancel") : okBtn).focus(), 30);
  return new Promise((resolve) => (dialogResolve = resolve));
}

function closeDialog(result) {
  $("overlay").hidden = true;
  if (dialogResolve) { const r = dialogResolve; dialogResolve = null; r(result); }
}

$("dlgOk").onclick = () => closeDialog(true);
$("dlgCancel").onclick = () => closeDialog(false);
$("overlay").addEventListener("mousedown", (e) => { if (e.target === $("overlay") && !$("dlgCancel").hidden) closeDialog(false); });
document.addEventListener("keydown", (e) => {
  if ($("overlay").hidden) return;
  if (e.key === "Escape") closeDialog(false);
});

function toast(text, ok = true) {
  const el = document.createElement("div");
  el.className = "toast" + (ok ? "" : " err");
  el.textContent = text;
  $("toasts").appendChild(el);
  setTimeout(() => { el.classList.add("out"); setTimeout(() => el.remove(), 300); }, ok ? 4500 : 8000);
}

// ---------------------------------------------------------------- window chrome & navigation

$("titlebar").addEventListener("mousedown", (e) => {
  if (e.button === 0 && !e.target.closest(".window-buttons")) send("drag");
});
$("btnMin").onclick = () => send("minimize");
$("btnClose").onclick = () => send("close");

document.querySelectorAll(".nav-item").forEach((btn) => {
  btn.onclick = () => {
    document.querySelectorAll(".nav-item").forEach((b) => b.classList.toggle("active", b === btn));
    document.querySelectorAll(".page").forEach((p) => p.classList.toggle("active", p.id === "page-" + btn.dataset.page));
    $("page-" + btn.dataset.page).parentElement.scrollTop = 0;
    send("refresh");
  };
});

// ---------------------------------------------------------------- backups page

function renderHero() {
  const sum = state.summary, set = state.settings;
  const last = parseDate(sum.lastBackup);
  const periodDays = { Daily: 1, Weekly: 7, Monthly: 31 }[set.period] || 7;
  const fresh = last && (Date.now() - last) / 86400000 <= (set.autoBackup ? periodDays * 1.5 : 31);
  $("statusRing").classList.toggle("warn", !fresh);

  if (!last) $("heroTitle").innerHTML = 'No backups <em class="warn">yet</em>';
  else if (fresh) $("heroTitle").innerHTML = "Your settings are <em>backed up</em>";
  else $("heroTitle").innerHTML = 'Your last backup is <em class="warn">getting old</em>';

  const parts = [];
  parts.push(last ? "Last backup: <b>" + esc(rel(last)) + "</b>" : "Click <b>Back up now</b> to make your first one.");
  if (!set.autoBackup) parts.push("Automatic backups: <b>off</b>");
  else {
    const next = parseDate(sum.nextAuto);
    let when;
    if (!next || next <= Date.now()) when = sum.gameRunning ? "when you close the game" : "due now";
    else when = rel(next);
    parts.push("Next automatic backup: <b>" + esc(when) + "</b>");
  }
  if (sum.gameRunning) parts.push('<span class="chip-run">● WoW is running</span>');
  $("heroSub").innerHTML = parts.map((p) => "<span>" + p + "</span>").join("");

  const chosen = state.versions.filter((v) => v.wtf || v.iface);
  $("backupWhat").innerHTML = chosen.length
    ? "Backs up " + chosen.map((v) => "<b>" + esc(v.name) + "</b> (" + (v.wtf && v.iface ? "WTF + Interface" : v.wtf ? "WTF" : "Interface") + ")").join(" · ")
    : '<span style="color:var(--warn)">Nothing is selected to back up. Choose game versions in Settings.</span>';
}

function renderFilters() {
  const counts = {};
  state.backups.forEach((b) => { counts[b.flavor] = (counts[b.flavor] || 0) + 1; });
  const flavors = Object.keys(counts);
  if (filter !== "all" && !counts[filter]) filter = "all";
  if (flavors.length < 2) { $("filters").innerHTML = ""; return; }
  const names = {};
  state.backups.forEach((b) => (names[b.flavor] = b.flavorName));
  const chip = (id, label, n) =>
    '<button class="filter' + (filter === id ? " active" : "") + '" data-filter="' + esc(id) + '">' + esc(label) + " · " + n + "</button>";
  $("filters").innerHTML = chip("all", "All", state.backups.length) + flavors.map((f) => chip(f, names[f], counts[f])).join("");
  $("filters").querySelectorAll(".filter").forEach((b) => (b.onclick = () => { filter = b.dataset.filter; renderList(); renderFilters(); }));
}

function visibleBackups() {
  return state.backups.filter((b) => filter === "all" || b.flavor === filter);
}

function renderList() {
  const items = visibleBackups();
  const sum = state.summary;
  $("listSummary").textContent = state.backups.length
    ? state.backups.length + (state.backups.length === 1 ? " backup" : " backups") + " · " + sum.totalText
    : "";
  const free = $("freeChip");
  free.textContent = sum.freeText ? sum.freeText + " free on " + sum.drive : "";
  free.classList.toggle("low", sum.free >= 0 && sum.free < 5 * 1024 ** 3);
  free.title = state.settings.backupPath;

  $("selectBar").hidden = items.length === 0;
  if (!items.length) {
    $("backupList").innerHTML = state.backups.length
      ? '<div class="empty"><b>No backups for this version</b>Pick another filter above.</div>'
      : '<div class="empty"><b>No backups yet</b>Your backups will appear here. They are saved to ' + esc(state.settings.backupPath) + "</div>";
    updateSelection();
    return;
  }

  $("backupList").innerHTML = items.map((b) => {
    const d = parseDate(b.date);
    let nameHtml = "";
    if (b.name === "auto") nameHtml = '<span class="tag auto">AUTO</span>';
    else if (b.name === "before-restore") nameHtml = '<span class="tag safety">BEFORE RESTORE</span>';
    else if (b.name) nameHtml = '<span class="name" title="' + esc(b.name) + '">' + esc(b.name) + "</span>";
    const sel = selected.has(b.path);
    return '<div class="item' + (sel ? " selected" : "") + '" data-path="' + esc(b.path) + '">' +
      '<label class="check"><input type="checkbox" class="sel"' + (sel ? " checked" : "") + '><span class="box"></span></label>' +
      '<span class="badge ' + esc(b.flavor) + '">' + esc(b.flavorName) + "</span>" +
      '<div class="item-main"><div class="item-date">' + esc(fmtDate(d)) + '<span class="rel">' + esc(rel(d)) + "</span></div>" +
      '<div class="item-meta">' + contentTags(b.content) + nameHtml + "</div></div>" +
      '<div class="item-size">' + esc(b.sizeText) + "</div>" +
      '<div class="item-actions">' +
        '<button class="btn secondary small act-restore"' + (busy ? " disabled" : "") + ">Restore</button>" +
        '<button class="icon-btn act-show" title="Show in folder">' + ICONS.folder + "</button>" +
        '<button class="icon-btn danger act-delete" title="Delete"' + (busy ? " disabled" : "") + ">" + ICONS.trash + "</button>" +
      "</div></div>";
  }).join("");
  updateSelection();
}

function findBackup(path) { return state.backups.find((b) => b.path === path); }

$("backupList").addEventListener("change", (e) => {
  if (!e.target.classList.contains("sel")) return;
  const path = e.target.closest(".item").dataset.path;
  if (e.target.checked) selected.add(path); else selected.delete(path);
  e.target.closest(".item").classList.toggle("selected", e.target.checked);
  updateSelection();
});

$("backupList").addEventListener("click", async (e) => {
  const item = e.target.closest(".item");
  if (!item) return;
  const b = findBackup(item.dataset.path);
  if (!b) return;
  if (e.target.closest(".act-show")) send("showFile", { path: b.path });
  else if (e.target.closest(".act-restore")) confirmRestore(b);
  else if (e.target.closest(".act-delete")) confirmDelete([b]);
});

async function confirmRestore(b) {
  const folders = b.content === "Both" ? "WTF and Interface folders" : b.content + " folder";
  const ok = await dialog({
    title: "Restore this backup?",
    html: "Restore the <b>" + esc(b.flavorName) + "</b> backup from <b>" + esc(fmtDate(parseDate(b.date))) + "</b>" +
      (b.name && b.name !== "auto" ? " (“" + esc(b.name) + "”)" : "") + "?\n\n" +
      "This replaces your current " + folders + " in <b>_" + esc(b.flavor) + "_</b>. " +
      "A safety backup of them is made first (named “before-restore”), so you can undo this.\n\n" +
      "The game must be closed.",
    ok: "Restore",
  });
  if (ok) send("restore", { path: b.path });
}

async function confirmDelete(list) {
  const files = list.slice(0, 12).map((b) => esc(b.file)).join("<br>") + (list.length > 12 ? "<br>… and " + (list.length - 12) + " more" : "");
  const ok = await dialog({
    title: list.length === 1 ? "Delete this backup?" : "Delete " + list.length + " backups?",
    html: "This can’t be undone." + '<div class="files">' + files + "</div>",
    ok: "Delete", danger: true,
  });
  if (!ok) return;
  list.forEach((b) => selected.delete(b.path));
  send("delete", { paths: list.map((b) => b.path) });
}

function updateSelection() {
  const items = visibleBackups();
  const n = items.filter((b) => selected.has(b.path)).length;
  $("selectAll").checked = items.length > 0 && n === items.length;
  $("btnDeleteSel").hidden = n === 0;
  $("btnDeleteSel").textContent = "Delete selected (" + n + ")";
  $("btnDeleteSel").disabled = busy;
}

$("selectAll").onchange = (e) => {
  visibleBackups().forEach((b) => (e.target.checked ? selected.add(b.path) : selected.delete(b.path)));
  renderList();
};
$("btnDeleteSel").onclick = () => confirmDelete(visibleBackups().filter((b) => selected.has(b.path)));
$("btnOpenFolder").onclick = () => send("openFolder");

function startBackup() {
  if (busy) return;
  send("backup", { name: $("backupName").value.trim() });
  $("backupName").value = "";
}
$("btnBackup").onclick = startBackup;
$("backupName").addEventListener("keydown", (e) => { if (e.key === "Enter") startBackup(); });

function setBusy(on, stage, pct) {
  busy = on;
  $("btnBackup").disabled = on;
  $("progress").hidden = !on;
  if (on) {
    $("progressStage").textContent = stage || "Working";
    $("progressPct").textContent = (pct || 0) + "%";
    $("progressFill").style.width = (pct || 0) + "%";
  }
  document.querySelectorAll(".act-restore, .act-delete").forEach((b) => (b.disabled = on));
  $("btnDeleteSel").disabled = on;
}

// ---------------------------------------------------------------- settings page

function renderSettings() {
  const set = state.settings, sum = state.summary;
  $("optStartup").checked = set.runOnStartup;
  $("optAuto").checked = set.autoBackup;
  $("optUpdates").checked = set.checkUpdates;
  const logSel = $("optLogDays");
  if (![...logSel.options].some((o) => o.value === String(set.logDays))) {
    logSel.add(new Option("Keep " + set.logDays + " days", String(set.logDays)));
  }
  logSel.value = String(set.logDays);
  $("logSize").textContent = state.log.size > 0 ? state.log.sizeText : "empty";
  $("optPeriod").value = set.period;
  $("periodRow").classList.toggle("disabled", !set.autoBackup);
  if (set.autoBackup) {
    const last = parseDate(sum.lastAuto), next = parseDate(sum.nextAuto);
    $("autoHint").textContent = "Last automatic backup: " + (last ? rel(last) : "none yet") +
      " · Next: " + (!next || next <= Date.now() ? "now (once the game is closed)" : rel(next));
  } else $("autoHint").textContent = "Back up on a schedule, without clicking anything.";
  $("installPath").textContent = set.installPath;
  $("installPath").title = set.installPath;
  $("backupPath").textContent = set.backupPath;
  $("backupPath").title = set.backupPath;

  const grid = $("versionGrid");
  if (!state.versions.length) {
    grid.innerHTML = '<div class="vempty">No game versions (_retail_, _classic_, …) were found in the install folder.</div>';
    return;
  }
  const sw = (kind, on, has) =>
    '<div class="vcell"><label class="switch"><input type="checkbox" data-kind="' + kind + '"' + (on ? " checked" : "") +
    (!has && !on ? " disabled" : "") + "><span></span></label>" + (has ? "" : "no folder") + "</div>";
  grid.innerHTML = '<div class="vrow head"><span>Game version</span><span>WTF</span><span>Interface</span></div>' +
    state.versions.map((v) =>
      '<div class="vrow" data-id="' + esc(v.id) + '"><div class="vname">' + esc(v.name) + '<span class="folder">_' + esc(v.id) + "_</span></div>" +
      sw("wtf", v.wtf, v.hasWtf) + sw("iface", v.iface, v.hasUi) + "</div>").join("");
}

$("versionGrid").addEventListener("change", (e) => {
  const row = e.target.closest(".vrow");
  if (!row || !row.dataset.id) return;
  send("set", {
    key: "version", id: row.dataset.id,
    wtf: row.querySelector('[data-kind="wtf"]').checked,
    iface: row.querySelector('[data-kind="iface"]').checked,
  });
});
$("optStartup").onchange = (e) => send("set", { key: "runOnStartup", value: e.target.checked });
$("optAuto").onchange = (e) => send("set", { key: "autoBackup", value: e.target.checked });
$("optPeriod").onchange = (e) => send("set", { key: "period", value: e.target.value });
document.querySelectorAll("[data-browse]").forEach((b) => (b.onclick = () => send("browse", { which: b.dataset.browse })));

// ---------------------------------------------------------------- about page

$("btnCopySync").onclick = () => {
  navigator.clipboard.writeText($("syncCmds").textContent).then(() => toast("Commands copied"), () => toast("Couldn't copy", false));
};
$("btnLog").onclick = () => send("openLog");
$("btnOpenLog").onclick = () => send("openLog");
$("optLogDays").onchange = (e) => send("set", { key: "logDays", value: e.target.value });
$("btnClearLog").onclick = async () => {
  const ok = await dialog({
    title: "Delete the log?",
    html: "The log (" + esc(state.log.sizeText) + ") lists what WoW Vault has done. It's only useful for tracking down problems. Your backups and settings aren't affected.",
    ok: "Delete log", danger: true,
  });
  if (ok) send("clearLog");
};

// ---------------------------------------------------------------- updates

function renderUpdate() {
  const u = state.update;
  $("updateBanner").hidden = !u;
  if (u) {
    $("updateTitle").textContent = "WoW Vault " + u.version + " is available";
    $("updateSub").textContent = "You have " + state.version + ". Download the new zip, exit WoW Vault from the tray, and unzip it over your current WoW Vault folder. Your settings and backups stay.";
  }
  const last = parseDate(state.lastUpdateCheck);
  $("updateCheckText").textContent = u
    ? "Version " + u.version + " is available (see the Backups page)."
    : last ? "Up to date · last checked " + rel(last) : "";
}

$("btnUpdate").onclick = () => send("openReleases");
$("btnUpdateNotes").onclick = async () => {
  const u = state.update;
  const notes = (u.notes || "").trim();
  const open = await dialog({
    title: u.title || "WoW Vault " + u.version,
    html: notes ? '<div class="notes">' + esc(notes) + "</div>" : "No release notes.",
    ok: "Open on GitHub", cancel: "Close",
  });
  if (open) send("openReleases");
};
$("btnCheckUpdates").onclick = () => { send("checkUpdates"); toast("Checking for updates…"); };
$("btnReleases").onclick = () => send("openReleases");
$("optUpdates").onchange = (e) => send("set", { key: "checkUpdates", value: e.target.checked });

// ---------------------------------------------------------------- messages from the app

function render() {
  $("versionText").textContent = "Version " + state.version;
  $("aboutVersion").textContent = state.version;
  const paths = new Set(state.backups.map((b) => b.path));
  [...selected].forEach((p) => { if (!paths.has(p)) selected.delete(p); });
  renderHero();
  renderFilters();
  renderList();
  renderSettings();
  setBusy(state.busy, state.stage, state.pct);
  renderUpdate();
}

if (host) {
  host.addEventListener("message", (e) => {
    const m = e.data;
    if (!m || !m.type) return;
    if (m.type === "state") { state = m; render(); }
    else if (m.type === "op") {
      if (m.state === "start") setBusy(true, m.stage, 0);
      else if (m.state === "progress") setBusy(true, m.stage, m.pct);
      else setBusy(false);
    }
    else if (m.type === "alert") dialog({ title: m.title, html: esc(m.text), cancel: null });
    else if (m.type === "toast") toast(m.text, m.ok);
  });
  send("ready");
}

// relative times ("2 minutes ago") stay current while the window is open
setInterval(() => { if (state) { renderHero(); renderSettings(); } }, 30000);
