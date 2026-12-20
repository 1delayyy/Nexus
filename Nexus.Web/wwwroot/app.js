const $ = (s) => document.querySelector(s);
let games = [];
let selectedId = null;

const esc = (s) => String(s ?? "").replace(/[&<>"']/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));

async function api(path, body) {
  const r = await fetch(path, body ? {
    method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(body),
  } : undefined);
  if (!r.ok) throw new Error(`${r.status} ${await r.text()}`);
  return r.json().catch(() => ({}));
}

function showStatus(msg) {
  const el = $("#status");
  el.textContent = msg; el.hidden = false;
  clearTimeout(showStatus._t);
  showStatus._t = setTimeout(() => (el.hidden = true), 6000);
}

async function load() {
  games = await api("/api/games");
  if (!games.length) { $("#content").innerHTML = "<h1>No gacha launchers found</h1><p class='sub'>Install a game, then hit Rescan.</p>"; return; }
  if (!selectedId || !games.some((g) => g.id === selectedId)) selectedId = games[0].id;
  render();
}

function render() {
  $("#games").innerHTML = games.map((g) => `
    <button class="game-btn ${g.id === selectedId ? "selected" : ""} ${g.running ? "running" : ""}"
            data-id="${esc(g.id)}" style="--accent:${esc(g.accent)}" title="${esc(g.name)}">
      ${g.logoUrl ? `<img src="${esc(g.logoUrl)}" alt="">` : `<span class="initial">${esc(g.name[0] || "?")}</span>`}
      <span class="dot"></span>
    </button>`).join("");
  document.querySelectorAll(".game-btn").forEach((b) => b.addEventListener("click", () => { selectedId = b.dataset.id; render(); }));

  const g = games.find((x) => x.id === selectedId);
  const hero = $("#hero");
  hero.style.backgroundColor = g.accent;
  hero.style.backgroundImage = g.artUrl ? `url("${g.artUrl}")` : "none";
  const h = g.home || {};
  const opt = g.options.find((o) => o.id === g.selectedOption) || g.options[0];
  $("#content").innerHTML = `
    ${h.versionTitle ? `<div class="version">${esc(h.versionTitle)}</div>` : ""}
    <h1>${esc(h.headline || g.name)}</h1>
    <div class="sub">${esc(h.subheadline || g.tagline)}</div>
    <div class="row">
      <button id="startBtn" class="start-btn ${g.running ? "running" : ""}">${g.running ? "RUNNING — FOCUS" : esc(h.startLabel || "Start Game")}</button>
      ${g.options.length > 1 ? `<button id="optBtn" class="pill" title="Switch install">${esc(opt?.label || "")}</button>` : ""}
      <button id="stratBtn" class="pill" title="Launch mode">${esc(g.strategy)} mode</button>
    </div>
    ${h.eventTitle || h.eventText ? `<div class="card"><h3>${esc(h.eventTitle)}</h3><p>${esc(h.eventText)}</p></div>` : ""}
    ${h.news?.length ? `<div class="news"><ul>${h.news.map((n) => `<li>${esc(n.text)}<span class="date">${esc(n.date)}</span></li>`).join("")}</ul></div>` : ""}
    <div class="meta">${esc(g.name)} · ${esc(g.detected ? "auto-detected" : "configured")} · art: ${esc(g.assetSource || "bundled")} · install: ${esc(opt?.label || "")}</div>`;
  $("#startBtn").addEventListener("click", launch);
  $("#optBtn")?.addEventListener("click", async () => {
    const next = g.options[(g.options.indexOf(opt) + 1) % g.options.length];
    showStatus(`Switching to ${next.label}…`);
    const updated = await api(`/api/games/${g.id}/option`, { optionId: next.id });
    Object.assign(g, updated); render();
  });
  $("#stratBtn").addEventListener("click", async () => {
    const order = ["Auto", "Direct", "Hidden"];
    const next = order[(order.indexOf(g.strategy) + 1) % order.length];
    const updated = await api(`/api/games/${g.id}/strategy`, { strategy: next });
    Object.assign(g, updated); render();
  });
}

async function launch() {
  const btn = $("#startBtn");
  btn.disabled = true; btn.textContent = "STARTING…";
  try {
    const r = await api(`/api/games/${selectedId}/launch`);
    showStatus(r.message || r.result);
    setTimeout(load, 1500);
  } catch (e) {
    showStatus(`Launch failed: ${e.message}`);
    btn.disabled = false;
  }
}

async function rescan() {
  showStatus("Scanning for installed gacha launchers…");
  try {
    const r = await api("/api/rescan");
    games = r.games;
    $("#scanStatus").textContent = `Last scan: ${r.found} gacha launcher(s) found${r.changed ? " — library updated" : " — no changes"}.`;
    if (games.length && !games.some((g) => g.id === selectedId)) selectedId = games[0].id;
    render();
  } catch (e) { showStatus(`Rescan failed: ${e.message}`); }
}

// Poll running state only — don't re-render (would disturb the user mid-browse).
setInterval(async () => {
  try {
    const fresh = await api("/api/games");
    fresh.forEach((fg) => {
      const local = games.find((g) => g.id === fg.id);
      if (local) local.running = fg.running;
      const btn = document.querySelector(`.game-btn[data-id="${fg.id}"]`);
      if (btn) btn.classList.toggle("running", fg.running);
    });
    const g = games.find((x) => x.id === selectedId);
    const start = $("#startBtn");
    if (g && start) {
      start.classList.toggle("running", g.running);
      start.textContent = g.running ? "RUNNING — FOCUS" : (g.home?.startLabel || "Start Game");
    }
  } catch { /* server busy / restarting */ }
}, 4000);

$("#rescan").addEventListener("click", rescan);
$("#rescan2").addEventListener("click", rescan);
$("#settingsBtn").addEventListener("click", async () => {
  $("#settings").hidden = false;
  try {
    const s = await api("/api/settings");
    $("#limitEnabled").checked = s.downloadLimitEnabled;
    $("#limitSpeed").value = s.downloadSpeedMbps;
    updateLimitLabel();
  } catch { /* ignore */ }
});
$("#closeSettings").addEventListener("click", () => ($("#settings").hidden = true));
function updateLimitLabel() {
  $("#limitLabel").textContent = $("#limitEnabled").checked
    ? `Capped at ${$("#limitSpeed").value} MB/s` : "Unlimited";
}
$("#limitEnabled").addEventListener("change", saveDownload);
$("#limitSpeed").addEventListener("input", updateLimitLabel);
$("#limitSpeed").addEventListener("change", saveDownload);
async function saveDownload() {
  updateLimitLabel();
  await api("/api/settings/download", { limitEnabled: $("#limitEnabled").checked, maxSpeedMbps: +$("#limitSpeed").value });
}

load();
