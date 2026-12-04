// CLIKSTP status page. Plain script, no build step, no libraries, ES2017: the same file is meant to run inside an
// MSFS panel, where the API is reached at http://127.0.0.1:8780 rather than the page's own address.
(function () {
  "use strict";

  // Served by the app: same origin. In a panel (coui://): the app's default address, or window.CLIKSTP_API.
  var API = window.CLIKSTP_API || (/^https?:$/.test(location.protocol) ? "" : "http://127.0.0.1:8780");
  var COLUMNS = 21;   // the pad's OLED: 21 characters a line
  // Panel mode (/panel): the compact view the MSFS toolbar panel shows. ?poll=1 skips live events (for testing the
  // fallback the panel's browser may need).
  var PANEL = /\/panel\/?$/.test(location.pathname) || /[?&]panel(=1)?(&|$)/.test(location.search);
  var FORCE_POLL = /[?&]poll=1(&|$)/.test(location.search);
  // Remote: the page opened from another device on the network ("Phones on this network"). It shows the screen, the
  // tools and the frequencies, picks tools and works the encoders, but changes no tools or settings: the app refuses
  // those from there anyway.
  var REMOTE = /^https?:$/.test(location.protocol) && !/^(localhost|127\.0\.0\.1|\[::1\])$/i.test(location.hostname);
  if (REMOTE) document.documentElement.className += " remote";
  if (PANEL) {
    document.documentElement.className += " panel-mode";
    // A resized window (or VR panel) changes how much fits: keep the selected tool in the middle.
    window.addEventListener("resize", function () { if (typeof revealCurrent === "function") revealCurrent(); });
    // Always dark inside the sim: it matches the sim's own windows and doesn't glare in VR.
    document.documentElement.setAttribute("data-theme", "dark");
  }

  var state = {
    status: null,     // GET /api/status
    layout: null,     // GET /api/tools/layout: every tool, hidden ones included, in order
    layoutOrder: [],  // the "order" list in tools.json ([] = the shipped order)
    etag: null,       // tools.json version the layout was read from
    connected: false,
    readout: null,
    toolTab: savedToolTab(),   // which pad layer's tools the list shows: "normal" or "fd"
    simTab: savedSimTab(),     // and which sim's, while no sim is up: "msfs" or "xplane" (one that is up decides)
    padLayerSeen: null,        // the pad layer last reported, so a change can bring its tab forward
  };

  function savedToolTab() {
    try { return localStorage.getItem("clikstp.toolTab") === "fd" ? "fd" : "normal"; } catch (e) { return "normal"; }
  }

  function savedSimTab() {
    try { return localStorage.getItem("clikstp.simTab") === "xplane" ? "xplane" : "msfs"; } catch (e) { return "msfs"; }
  }

  function $(id) { return document.getElementById(id); }

  function el(tag, attrs, children) {
    var e = document.createElement(tag);
    if (attrs) Object.keys(attrs).forEach(function (k) {
      if (k === "text") e.textContent = attrs[k];
      else if (k === "class") e.className = attrs[k];
      else if (attrs[k] !== null && attrs[k] !== undefined && attrs[k] !== false) e.setAttribute(k, attrs[k] === true ? "" : attrs[k]);
    });
    (children || []).forEach(function (c) { if (c) e.appendChild(c); });
    return e;
  }

  // --- Talking to the app ---------------------------------------------------------------------

  function request(method, path, body, headers) {
    var init = { method: method, headers: headers || {} };
    if (body !== undefined) {
      init.body = JSON.stringify(body);
      init.headers["Content-Type"] = "application/json";
    }
    return fetch(API + path, init).then(function (r) {
      return r.text().then(function (text) {
        var data = null;
        try { data = text ? JSON.parse(text) : null; } catch (e) { data = null; }
        return { status: r.status, ok: r.ok, data: data, etag: r.headers.get("ETag") };
      });
    });
  }

  function post(path, body) { return request("POST", path, body).catch(function () { return null; }); }

  // --- The pad's screen and the connection lights ----------------------------------------------

  // What the firmware does to text: printable ASCII only, 21 columns.
  function padText(text) {
    var s = String(text || "").replace(/[^\x20-\x7e]/g, "?");
    return s.length > COLUMNS ? s.slice(0, COLUMNS) : s;
  }

  function showLines(line0, line1) {
    $("oled-0").textContent = padText(line0);
    $("oled-1").textContent = padText(line1);
  }

  function showScreen(tool, readout) {
    $("oled-0").textContent = padText(tool ? tool.screen : "");
    $("oled-1").textContent = padText(readout);
  }

  function light(id, on, fault, standby) {
    $(id).setAttribute("data-state", fault ? "fault" : standby ? "standby" : on ? "on" : "off");
  }

  function aircraftName(path) {
    if (!path) return null;
    var parts = String(path).split(/[\\/]/).filter(function (p) { return p; });
    if (parts.length > 1 && /\.(cfg|flt|air|acf)$/i.test(parts[parts.length - 1])) parts.pop();
    return parts.length ? parts[parts.length - 1] : path;
  }

  function hint(text, kind, action) {
    var h = $("hint");
    if (!text) { h.hidden = true; return; }
    h.hidden = false;
    h.textContent = text;
    h.setAttribute("data-kind", kind || "info");
    if (action) {
      var b = el("button", { type: "button", class: "quiet small hint-action", text: action.label });
      b.addEventListener("click", action.run);
      h.appendChild(b);
    }
  }

  function renderStatus() {
    var s = state.status;
    light("ann-app", state.connected, !state.connected && s !== null);
    if (!state.connected) {
      ["ann-sim", "ann-pad", "ann-bridge"].forEach(function (id) { light(id, false); });
      $("oled").setAttribute("data-dim", "true");
      hint("Can't reach the CLIKSTP app. Is it running? This page reconnects on its own.", "fault");
      setEncodersEnabled(false);
      return;
    }
    light("ann-app", true, false, s.app.running === false);   // amber while stopped
    if (!PANEL && !REMOTE) noteSims(s.app);
    $("ann-app").title = s.app.running === false ? "The CLIKSTP app: stopped (not using the pad or the sim)" : "The CLIKSTP app";
    $("oled").setAttribute("data-dim", s.pad.connected ? "false" : "true");
    light("ann-sim", s.sim.connected);
    light("ann-pad", s.pad.connected);
    var fdLayer = s.pad.connected && s.pad.layer === "fd";
    $("ann-pad").title = fdLayer ? "The pad: in its flight director layer (key 5)" : "The pad";
    $("oled-tag").hidden = !fdLayer;
    // The bridge is MSFS's: in X-Plane there's nothing to install, so its light goes away.
    var xplane = s.sim.connected && /^X-Plane/.test(s.sim.name);
    $("ann-bridge").hidden = xplane;
    light("ann-bridge", !!s.sim.bridge, s.sim.connected && !s.sim.bridge);
    $("ann-bridge").title = s.sim.bridge ? "The WASM bridge: " + s.sim.bridge : "The WASM bridge isn't answering";
    $("ann-sim").title = s.sim.name;
    setEncodersEnabled(true);

    if (s.app.running === false) hint(REMOTE ? "Stopped: CLIKSTP has let go of the pad and the sim." : "Stopped: CLIKSTP has let go of the pad and the sim. Start it again here or from the tray icon.", "info",
      REMOTE ? null : { label: "Start", run: function () { post("/api/app/start"); } });
    else if (!s.sim.connected && s.app.simConnectMissing) hint(REMOTE ? "MSFS can't be reached: SimConnect from the MSFS 2024 SDK isn't installed on the computer running CLIKSTP."
      : "MSFS can't be reached: SimConnect.dll and Microsoft.FlightSimulator.SimConnect.dll are missing from CLIKSTP's folder. Reinstalling CLIKSTP puts them back. "
        + "Or install the MSFS 2024 SDK (Developer Mode, then its Help menu) and, if it isn't in C:\\MSFS 2024 SDK, set msfs.simConnect in settings.json. CLIKSTP connects as soon as it finds them." + (s.app.sims && s.app.sims.indexOf("xplane") >= 0 ? " X-Plane works meanwhile." : ""), "fault");
    else if (!s.sim.connected) hint("Awaiting sim connection (" + s.sim.name + "). The tools appear once a sim is running.");
    else if (!s.pad.connected) hint("The pad isn't connected. Plug it in, and close VIA or any other app that has it open." + " The buttons here still work.");
    else if (!s.sim.bridge && !xplane) hint("The WASM bridge isn't answering, so GPS keys and some knobs won't work. Check that clikstp-bridge is in your Community folder.", "fault");
    else hint(null);

    state.readout = s.tool ? s.tool.readout : null;
    // No sim, no tools: the screen says so, as the pad's does.
    if (!s.tool && !s.sim.connected && s.app.running !== false) showLines("Awaiting sim", "connection");
    else showScreen(s.tool, state.readout);

    var name = aircraftName(s.sim.aircraft);
    $("aircraft").textContent = name || (s.sim.connected ? "None loaded" : "Sim not running");
    $("aircraft").title = s.sim.aircraft || "";

    var target = null;
    s.units.forEach(function (u) { if (u.keys) target = u; });
    $("keys-target").textContent = target ? target.label
      : s.sim.connected ? "Nothing: no GPS unit is switched on" : "Nothing until an aircraft is loaded";

    renderUnits();
    renderTools();
  }

  function renderUnits() {
    var list = $("units");
    list.textContent = "";
    var units = state.status ? state.status.units : [];
    if (!units.length) {
      list.appendChild(el("li", { class: "empty", text: "None found. Units appear when an aircraft with a GNS, GTN, G3X or G5 is loaded." }));
      return;
    }
    units.forEach(function (u) {
      list.appendChild(el("li", null, [
        el("span", { class: "unit-name", text: u.label }),
        el("span", { class: "unit-variant", text: u.variant }),
        u.keys ? el("span", { class: "tag tag-keys", text: "Keys" }) : null,
        u.active ? null : el("span", { class: "tag tag-off", text: "Switched off" }),
      ]));
    });
  }

  function setEncodersEnabled(on) {
    var buttons = document.querySelectorAll(".encoder button");
    for (var i = 0; i < buttons.length; i++) buttons[i].disabled = !on;
  }

  // --- Tools ---------------------------------------------------------------------------------

  function offeredIds() {
    var ids = {};
    if (state.status) state.status.tools.forEach(function (t) { if (t.available) ids[t.id] = true; });
    return ids;
  }

  function renderTools() {
    // Mid-drag the rows are being moved by hand: rebuilding them would drop the one under the pointer. Catch up after.
    if (drag) { drag.stale = true; return; }
    var list = $("tools");
    var focusedKey = document.activeElement && document.activeElement.getAttribute("data-key");
    var scrolled = list.scrollTop;   // in the panel the list scrolls by itself; rebuilding it mustn't reset that
    list.textContent = "";
    if (!state.layout) {
      list.appendChild(el("li", { class: "empty", text: state.connected ? "Loading the tools..." : "The tools show once the app is reachable." }));
      return;
    }
    var offered = offeredIds();
    var current = state.status && state.status.tool ? state.status.tool.id : null;
    var tools = state.layout;
    var simUp = !!(state.status && state.status.sim.connected);
    var sims = simContext(), simOf = sims.simOf;
    // A tab per pad layer and sim: the big encoder only visits a layer's tools while the pad is in that layer (key 5),
    // and only the running sim's. While a sim is up (or the build can only drive X-Plane) the other sim's tabs go.
    var padLayer = state.status ? (state.status.pad.layer === "fd" ? "fd" : "normal") : null;
    followPad(padLayer);
    var padFd = padLayer === "fd";
    var sim = tabSim(sims);
    // The panel has no room for tabs: it shows the layer the pad is in.
    var tab = PANEL ? (padLayer || "normal") : state.toolTab;
    // Remote: the tools the big encoder can visit in this aircraft (a layer the pad isn't in still shows its own).
    if (REMOTE) tools = tools.filter(function (t) {
      return !t.hidden && (offered[t.id] || !simUp || layerOf(t) !== (padLayer || "normal"));
    });
    renderToolTabs(tools, sims, padLayer, tab, sim);
    tools = tools.filter(function (t) { return inTab(t, tab, sim, simOf); });

    // Two tools with the same name (a shipped one and a template, say): show their ids to tell them apart.
    var seen = {}, shared = {};
    tools.forEach(function (t) { var k = t.label.toLowerCase(); if (seen[k]) shared[k] = true; seen[k] = true; });

    function row(t, i, group) {
      var isOffered = !!offered[t.id];
      // In the panel: just the tools the big encoder can land on, to tap and select.
      if (PANEL && (t.hidden || (!isOffered && simUp))) return;
      var isCurrent = t.id === current;
      // A layer's tools are only offered while the pad is in it (out of reach, the app is in the normal layer).
      var offLayer = layerOf(t) !== (padLayer || "normal");
      // A tool for the other sim is switched off while this one is connected (not saved: it's back in its own sim).
      var otherSim = isOtherSim(t);
      var toggle = el("input", { type: "checkbox", "aria-label": "Show " + t.label, "data-key": "show:" + t.id });
      toggle.checked = !t.hidden && !otherSim;
      if (otherSim) {
        toggle.disabled = true;
        toggle.title = (simOf[t.id] === "xplane" ? "An X-Plane tool" : "An MSFS tool") + ": off while " + state.status.sim.name + " is the sim.";
      }
      toggle.addEventListener("change", function () { setHidden(t.id, !toggle.checked); });

      var name = el("button", {
        type: "button", class: "tool-name", text: t.label, "data-key": "pick:" + t.id,
        disabled: !isOffered || isCurrent,
        title: isCurrent ? "Selected" : isOffered ? "Select " + t.label : t.hidden ? "Hidden"
          : offLayer && simUp ? "Offered while the pad is in its " + (layerOf(t) === "fd" ? "FD" : "normal") + " layer (key 5)" : "Not offered in this aircraft",
      });
      name.addEventListener("click", function () { post("/api/tools/" + encodeURIComponent(t.id) + "/select"); });

      // The grip: drag a tool by it to move it (the ▲ ▼ buttons do the same from the keyboard).
      var grip = otherSim ? el("span", { class: "grip" }) :
        el("span", { class: "grip", title: "Drag to move " + t.label, "aria-hidden": "true" });
      if (!otherSim) grip.addEventListener(DRAG.down, function (e) { startDrag(e, t.id); });

      var up = el("button", { type: "button", "aria-label": "Move " + t.label + " up", disabled: otherSim || i === 0, "data-key": "up:" + t.id },
        [el("span", { class: "icon icon-up", "aria-hidden": "true" })]);
      var down = el("button", { type: "button", "aria-label": "Move " + t.label + " down", disabled: otherSim || i === group.length - 1, "data-key": "down:" + t.id },
        [el("span", { class: "icon icon-down", "aria-hidden": "true" })]);
      var edit = el("button", { type: "button", class: "edit", text: "Edit", "aria-label": "Edit " + t.label, "data-key": "edit:" + t.id });
      edit.addEventListener("click", function () { if (window.CLIKSTP_EDITOR) window.CLIKSTP_EDITOR.open(t.id); });
      up.addEventListener("click", function () { move(t.id, -1); });
      down.addEventListener("click", function () { move(t.id, 1); });

      var tags = [];
      if (shared[t.label.toLowerCase()]) tags.push(el("span", { class: "tool-id", text: t.id }));
      if (isCurrent && state.readout) tags.push(el("span", { class: "readout", text: state.readout }));
      if (!t.hidden && !isOffered && simUp && offLayer) { /* the tab says which layer is live */ }
      else if (!t.hidden && !isOffered && simUp) tags.push(el("span", { class: "note", text: "Not in this aircraft" }));
      // A tool with no sim of its own sits in both sims' tabs.
      if (!simOf[t.id] && state.status) tags.push(el("span", { class: "tag", text: "Either sim", title: "Its actions work in MSFS and X-Plane" }));
      if (t.source === "yours") tags.push(el("span", { class: "tag", text: "Yours", title: "Defined in your tools.json" }));
      if (t.source === "changed") tags.push(el("span", { class: "tag", text: "Changed", title: "Your tools.json replaces the shipped version" }));

      var li = el("li", {
        class: "tool", "data-current": isCurrent ? "true" : "false", "data-pickable": REMOTE && isOffered && !isCurrent ? "true" : null, "data-hidden": t.hidden || otherSim ? "true" : "false",
        "data-offered": isOffered || t.hidden ? "true" : "false",
        "data-id": t.id, "data-drag": otherSim ? null : "true", "data-group": layerOf(t),
      }, [
        grip,
        el("label", { class: "switch" }, [toggle, el("span")]),
        el("div", { class: "tool-main" }, [name].concat(tags)),
        edit,
        el("div", { class: "move" }, [up, down]),
      ]);
      // On a phone the whole row picks the tool (the name button is still there for the keyboard and screen readers).
      // Not from the grip or the ▲ ▼ buttons: those move it.
      if (REMOTE) li.addEventListener("click", function (e) {
        if (e.target === name || name.disabled || (e.target.closest && e.target.closest(".grip, .move"))) return;
        name.click();
      });
      list.appendChild(li);
    }

    if (tab === "fd" && !PANEL) {
      var keys = (state.status && state.status.fdKeys) || [];
      var keyText = keys.length
        ? "Its keys here: " + keys.map(function (k) { return k.key + " " + k.label; }).join(", ") + "."
        : simUp ? "Its keys do nothing in this aircraft yet (fdKeys in tools.json)." : "";
      list.appendChild(el("li", { class: "tools-group tools-group-fd" }, [
        el("p", { class: "help", text: (padFd ? "The pad is in its FD layer: the big encoder is visiting these now. "
          : "The big encoder visits these while the pad is in its FD layer (double-tap or hold key 5). ") + keyText }),
      ]));
    }
    tools.forEach(row);
    if (!tools.length && !PANEL) {
      list.appendChild(el("li", { class: "empty", text: "No " + (tab === "fd" ? "FD layer" : "normal layer") + " tools for " + SIM_NAMES[sim] + "." +
        (tab === "fd" && !REMOTE ? " Set a tool's Pad layer to FD layer in its editor, or make one with New tool." : "") }));
    }

    // Keep keyboard focus on the control that was just used (the list and the tabs were rebuilt under it).
    if (focusedKey) {
      var again = $("tools-view").querySelector('[data-key="' + focusedKey.replace(/"/g, '\\"') + '"]');
      if (again && !again.disabled) again.focus();
    }

    list.scrollTop = scrolled;
    if (PANEL && current !== state.revealed) {
      state.revealed = current;
      revealCurrent();
    }
  }

  // Panel: centre the selected tool in the list, so the tools either side (where the big encoder goes next) show.
  function revealCurrent() {
    var list = $("tools");
    var cur = list.querySelector('.tool[data-current="true"]');
    if (!cur || list.scrollHeight <= list.clientHeight) return;
    var target = cur.offsetTop - (list.clientHeight - cur.offsetHeight) / 2;
    list.scrollTop = Math.max(0, Math.min(target, list.scrollHeight - list.clientHeight));
  }

  function loadLayout() {
    return request("GET", "/api/tools/layout").then(function (r) {
      if (r.ok) {
        state.layout = r.data.tools;
        state.etag = r.data.etag;
        // The order tools.json pins, kept when only showing or hiding. A full order is only written once something is
        // moved, so until then new shipped tools keep arriving in their shipped place.
        state.layoutOrder = r.data.order;
        if (state.readError) { saved(null); state.readError = false; }   // keep "Saved" and save warnings showing
      } else {
        state.readError = true;
        saved(r.data && r.data.error ? r.data.error : "Couldn't read the tools.", true);
      }
      renderTools();
    }).catch(function () { /* offline: the status light says so */ });
  }

  // tools.json may have been edited by hand or by another page: refetch the layout only when its version moved.
  function refreshLayoutIfChanged() {
    return fetch(API + "/api/config/tools", { method: "HEAD" }).then(function (r) {
      var tag = r.headers.get("ETag");
      if (!state.layout || tag !== state.etag) return loadLayout();
    }).catch(function () {});
  }

  function setHidden(id, hidden) {
    state.layout.forEach(function (t) { if (t.id === id) t.hidden = hidden; });
    saveLayout(null);
  }

  // Which sim each tool is for ("msfs", "xplane", or none: either), and which sim is up. Before any sim connects, the
  // only sim the app looks for counts as up: one ticked in "Sims you fly", or X-Plane in a build without MSFS.
  function simContext() {
    var simOf = {}, s = state.status;
    if (s) s.tools.forEach(function (t) { simOf[t.id] = t.sim; });
    var on = s && s.app.sims && s.app.sims.length ? s.app.sims : s && s.app.msfs === false ? ["xplane"] : ["msfs", "xplane"];
    var active = s && s.sim.connected ? (/^X-Plane/.test(s.sim.name) ? "xplane" : "msfs") : on.length === 1 ? on[0] : null;
    return { simOf: simOf, active: active };
  }

  function layerOf(t) { return t.layer === "fd" ? "fd" : "normal"; }

  // --- Layer and sim tabs ---------------------------------------------------------------------
  // A tab per pad layer (Normal, FD layer) for each sim, after the sim's name. While a sim is up only its two tabs show; the other sim's
  // come back when it exits. The list opens on the tab picked last; when the pad changes layer (key 5), its tab comes
  // forward, so the list shows what the big encoder is visiting. Not saved: only a click on a tab is.

  var LAYERS = [{ layer: "normal", label: "Normal" }, { layer: "fd", label: "FD layer" }];
  var SIM_NAMES = { msfs: "MSFS", xplane: "X-Plane" };

  // The sim whose tools the list shows: the one that's up, else the tab picked last.
  function tabSim(sims) { return (sims || simContext()).active || state.simTab; }

  // A tool with no sim of its own (its actions work in either) shows in both sims' tabs.
  function inTab(t, layer, sim, simOf) { return layerOf(t) === layer && (!simOf[t.id] || simOf[t.id] === sim); }

  function followPad(layer) {
    if (!layer || layer === state.padLayerSeen) return;
    var first = state.padLayerSeen === null;
    state.padLayerSeen = layer;
    if (!(first && layer === "normal")) state.toolTab = layer;   // a pad found in its normal layer keeps the saved tab
  }

  function pickTab(layer, sim, focus) {
    state.toolTab = layer;
    try { localStorage.setItem("clikstp.toolTab", layer); } catch (e) { /* private window: no memory */ }
    if (!simContext().active) {   // with a sim up there's only its tabs: nothing to remember
      state.simTab = sim;
      try { localStorage.setItem("clikstp.simTab", sim); } catch (e) {}
    }
    // the layer tabs interact with the pad's layer, just as the 5 key does.
    // only pick up the tooling that's listed
    var appLayer = state.status ? (state.status.pad.layer === "fd" ? "fd" : "normal") : null;
    if (!PANEL && state.connected && state.status.app.running !== false && appLayer && appLayer !== layer)
      post("/api/layer", { layer: layer });
    renderTools();
    if (focus) { var b = $("tab-" + layer + "-" + sim); if (b) b.focus(); }
  }

  function renderToolTabs(tools, sims, padLayer, tab, sim) {
    var bar = $("tool-tabs");
    bar.hidden = PANEL;
    if (PANEL) return;
    bar.textContent = "";
    var tabs = [];
    (sims.active ? [sims.active] : ["msfs", "xplane"]).forEach(function (s) {
      LAYERS.forEach(function (d) { tabs.push({ layer: d.layer, label: d.label, sim: s }); });
    });
    tabs.forEach(function (d, n) {
      // Each sim's pair of tabs follows its name in a bubble (for screen readers, the name is in each tab instead).
      if (n === 0 || tabs[n - 1].sim !== d.sim)
        bar.appendChild(el("span", { class: "tab-sim" + (n > 0 ? " tab-sim-next" : ""), "data-sim": d.sim, "aria-hidden": "true", text: SIM_NAMES[d.sim] }));
      var count = tools.filter(function (t) { return inTab(t, d.layer, d.sim, sims.simOf); }).length;
      var live = padLayer === d.layer;
      var selected = tab === d.layer && sim === d.sim;
      var b = el("button", {
        type: "button", role: "tab", id: "tab-" + d.layer + "-" + d.sim, "data-key": "tab:" + d.layer + "-" + d.sim,
        class: "tool-tab",
        "aria-selected": selected ? "true" : "false", "aria-controls": "tools-panel", tabindex: selected ? "0" : "-1",
        title: live ? "The pad is in this layer" : d.layer === "fd" ? "Double-tap or hold key 5 on the pad for this layer" : null,
      }, [
        live ? el("span", { class: "tab-live", "aria-hidden": "true" }) : null,
        el("span", { text: d.label }),
        el("span", { class: "visually-hidden", text: " " + SIM_NAMES[d.sim] }),
        el("span", { class: "tab-count", text: String(count), "aria-label": count + (count === 1 ? " tool" : " tools") }),
        live ? el("span", { class: "visually-hidden", text: " (pad is in this layer)" }) : null,
      ]);
      b.addEventListener("click", function () { if (!selected) pickTab(d.layer, d.sim, false); });
      // Arrow keys, Home and End move between the tabs (and show them), as tabs do.
      b.addEventListener("keydown", function (e) {
        var to = e.key === "ArrowRight" ? n + 1 : e.key === "ArrowLeft" ? n - 1 : e.key === "Home" ? 0 : e.key === "End" ? tabs.length - 1 : null;
        if (to === null) return;
        e.preventDefault();
        var next = tabs[(to + tabs.length) % tabs.length];
        pickTab(next.layer, next.sim, true);
      });
      bar.appendChild(b);
    });
    $("tools-panel").setAttribute("aria-labelledby", "tab-" + tab + "-" + sim);
  }

  function isOtherSim(t) {
    var c = simContext();
    return !!(c.simOf[t.id] && c.active && c.simOf[t.id] !== c.active);
  }

  // Swap with the next tool up or down among those shown (the other tabs' tools, out of sight, are stepped over).
  function move(id, by) {
    var tools = state.layout;
    var i = -1;
    tools.forEach(function (t, n) { if (t.id === id) i = n; });
    var j = i + by;
    // ...and the other tabs' (layer or sim): a tool only moves among the tools of its tab.
    var sims = simContext(), sim = tabSim(sims);
    // ...and, in the panel and on a phone, the tools not listed there (hidden, or not in this aircraft).
    while (j >= 0 && j < tools.length && i >= 0 && !(inTab(tools[j], layerOf(tools[i]), sim, sims.simOf) && listed(tools[j].id))) j += by;
    if (i < 0 || j < 0 || j >= tools.length) return;
    var t = tools[i]; tools[i] = tools[j]; tools[j] = t;
    saveLayout(tools.map(function (x) { return x.id; }));
  }

  // In the panel the list scrolls itself on the mouse wheel: the MSFS panel's browser, running this page in a frame,
  // doesn't always scroll a box that overflows. Its older "mousewheel" event too, but not both for one turn.
  if (PANEL) (function () {
    var list = $("tools"), handled = 0;
    list.addEventListener("wheel", function (e) {
      e.preventDefault();
      handled = Date.now();
      list.scrollTop += e.deltaY * (e.deltaMode === 1 ? 40 : e.deltaMode === 2 ? list.clientHeight : 1);
    });
    list.addEventListener("mousewheel", function (e) {
      if (Date.now() - handled < 50) return;
      e.preventDefault();
      list.scrollTop -= e.wheelDelta;
    });
  })();

  function listed(id) { return !!$("tools").querySelector('.tool[data-id="' + String(id).replace(/"/g, '\\"') + '"]'); }

  // --- Dragging a tool to a new place ---------------------------------------------------------
  // Pointer events, so it works with a mouse, a pen or a finger. The rows move apart live as the tool passes them; the
  // order is saved once, when it's let go. Escape (or the browser taking the pointer back) puts everything back.
  // The window listens rather than the grip capturing the pointer: moving the row in the page drops a capture.
  var drag = null;

  // Pointer events where there are any; the mouse's own events where there aren't (the MSFS panel's browser).
  var DRAG = window.PointerEvent ? { down: "pointerdown", move: "pointermove", up: "pointerup", cancel: "pointercancel" }
    : { down: "mousedown", move: "mousemove", up: "mouseup", cancel: null };

  function startDrag(e, id) {
    if (drag || (e.button !== undefined && e.button > 0)) return;
    var li = e.currentTarget.parentNode;
    e.preventDefault();   // no text selection, no scrolling on touch
    // A tool moves among its own layer's tools only (the FD tools are a group of their own).
    drag = { id: id, li: li, group: li.getAttribute("data-group"), pointer: e.pointerId, y: e.clientY, before: null, scroll: 0, stale: false };
    drag.before = dragIds();
    li.classList.add("dragging");
    document.documentElement.classList.add("is-dragging");
    window.addEventListener(DRAG.move, onDragMove);
    window.addEventListener(DRAG.up, onDragEnd);
    if (DRAG.cancel) window.addEventListener(DRAG.cancel, onDragCancel);
    window.addEventListener("blur", onDragCancel);
    document.addEventListener("keydown", onDragKey);
  }

  // The rows a tool can be dropped among: this sim's tools (the other sim's, folded away below, keep their places).
  function dragRows() {
    var rows = Array.prototype.slice.call($("tools").querySelectorAll('.tool[data-drag="true"]'));
    return drag ? rows.filter(function (r) { return r.getAttribute("data-group") === drag.group; }) : rows;
  }
  function dragIds() { return dragRows().map(function (r) { return r.getAttribute("data-id"); }); }

  function onDragMove(e) {
    if (!drag || e.pointerId !== drag.pointer) return;
    drag.y = e.clientY;
    placeDragged();
    // Near the top or bottom of the window (or of the panel's list), scroll so a tool can travel the whole list.
    var edge = 48, box = scrollBox(), top = box === window ? 0 : box.getBoundingClientRect().top,
        bottom = box === window ? window.innerHeight : box.getBoundingClientRect().bottom;
    drag.scroll = e.clientY < top + edge ? -Math.ceil((top + edge - e.clientY) / 4)
      : e.clientY > bottom - edge ? Math.ceil((e.clientY - (bottom - edge)) / 4) : 0;
    if (drag.scroll && !drag.scrolling) { drag.scrolling = true; requestAnimationFrame(autoScroll); }
  }

  function scrollBox() { var l = $("tools"); return l.scrollHeight > l.clientHeight + 1 ? l : window; }

  function autoScroll() {
    if (!drag || !drag.scroll) { if (drag) drag.scrolling = false; return; }
    var box = scrollBox();
    if (box === window) window.scrollBy(0, drag.scroll); else box.scrollTop += drag.scroll;
    placeDragged();
    requestAnimationFrame(autoScroll);
  }

  // Put the dragged row where the pointer is: before the first row whose middle is below it.
  function placeDragged() {
    var rows = dragRows(), li = drag.li, target = null;
    for (var i = 0; i < rows.length; i++) {
      if (rows[i] === li) continue;
      var r = rows[i].getBoundingClientRect();
      if (drag.y < r.top + r.height / 2) { target = rows[i]; break; }
    }
    var last = rows[rows.length - 1];
    if (target === li.nextSibling || (!target && (li === last || last.nextSibling === li))) return;
    // Slide the rows that make way instead of letting them jump (FLIP: note where they were, move, animate back).
    var was = rows.map(function (r) { return r.getBoundingClientRect().top; });
    if (target) target.parentNode.insertBefore(li, target);
    else last.parentNode.insertBefore(li, last.nextSibling);
    rows.forEach(function (r, n) {
      if (r === li) return;
      var dy = was[n] - r.getBoundingClientRect().top;
      if (!dy) return;
      r.style.transition = "none";
      r.style.transform = "translateY(" + dy + "px)";
      requestAnimationFrame(function () { r.style.transition = ""; r.style.transform = ""; });
    });
  }

  function stopDrag() {
    var d = drag;
    drag = null;
    window.removeEventListener(DRAG.move, onDragMove);
    window.removeEventListener(DRAG.up, onDragEnd);
    if (DRAG.cancel) window.removeEventListener(DRAG.cancel, onDragCancel);
    window.removeEventListener("blur", onDragCancel);
    document.removeEventListener("keydown", onDragKey);
    d.li.classList.remove("dragging");
    document.documentElement.classList.remove("is-dragging");
    return d;
  }

  function onDragEnd(e) {
    if (!drag || e.pointerId !== drag.pointer) return;
    var d = stopDrag(), after = dragIds();
    if (after.join("\n") === d.before.join("\n")) { if (d.stale) renderTools(); return; }
    // Write the new order into the full list: this sim's tools take their new order, the other sim's keep their slots.
    var byId = {}, next = 0;
    state.layout.forEach(function (t) { byId[t.id] = t; });
    var moved = {};
    after.forEach(function (id) { moved[id] = true; });
    state.layout = state.layout.map(function (t) { return moved[t.id] ? byId[after[next++]] : t; });
    saveLayout(state.layout.map(function (t) { return t.id; }));
  }

  function onDragCancel(e) {
    if (!drag || (e.pointerId !== undefined && e.pointerId !== drag.pointer)) return;
    stopDrag();
    renderTools();   // back to the saved order
  }

  function onDragKey(e) { if (e.key === "Escape") { e.preventDefault(); onDragCancel({}); } }

  // order: the full list of ids in the new order, [] for the shipped order, or null to keep the current one.
  function saveLayout(order) {
    var hide = state.layout.filter(function (t) { return t.hidden; }).map(function (t) { return t.id; });
    if (order === null) order = state.layoutOrder || [];
    renderTools();
    saved("Saving...");
    return request("PUT", "/api/tools/layout", { hide: hide, order: order }, { "If-Match": state.etag }).then(function (r) {
      if (r.ok) {
        state.etag = r.data.etag;
        state.layoutOrder = order;
        saved(r.data.warnings && r.data.warnings.length ? "Saved. " + r.data.warnings.join(" ") : "Saved");
        return loadLayout();
      }
      if (r.status === 412) {
        saved("tools.json was changed somewhere else, so this list was reloaded. Make your change again.", true);
        return loadLayout();
      }
      saved(r.data && r.data.error ? r.data.error : "Couldn't save.", true);
      return loadLayout();
    }).catch(function () {
      saved("Couldn't reach the app. Nothing was saved.", true);
    });
  }

  // --- Sims you fly ----------------------------------------------------------------------------
  // Two checkboxes saved to settings.json's msfs.enabled and xplane.enabled. A sim that's off isn't looked for, and its
  // tools' tabs go. One stays on: unticking the last one puts it back. A build without MSFS has nothing to choose.
  var SIM_KEYS = ["msfs", "xplane"];
  var simPick = { etag: null, choices: null, busy: false, seen: null };

  function simBox(key) { return document.querySelector('.sims input[data-sim="' + key + '"]'); }

  function showSims(c) {
    simPick.choices = c;
    SIM_KEYS.forEach(function (k) { simBox(k).checked = !!c[k]; });
    $("sims").disabled = false;
  }

  function loadSims() {
    if (PANEL || REMOTE) return Promise.resolve();
    return request("GET", "/api/settings/sims").then(function (r) {
      if (!r.ok || !r.data) return;
      simPick.etag = r.data.etag;
      if (!simPick.busy) showSims(r.data);
    }).catch(function () { /* offline: the boxes stay as they were */ });
  }

  // The status says which sims the app looks for: when that changes (a save, or a hand edit), the boxes catch up.
  function noteSims(app) {
    $("sims").hidden = app.msfs === false;
    var key = (app.sims || []).join(",");
    if (simPick.seen !== null && key !== simPick.seen && !simPick.busy) loadSims();
    simPick.seen = key;
  }

  function saveSims(c, retried) {
    showSims(c);
    simPick.busy = true;
    simsState("Saving...");
    return request("PUT", "/api/settings/sims", { msfs: !!c.msfs, xplane: !!c.xplane }, simPick.etag ? { "If-Match": simPick.etag } : {}).then(function (r) {
      simPick.busy = false;
      if (r.ok) {
        simPick.etag = r.data.sims.etag;
        showSims(r.data.sims);
        simsState("Saved");
        return;
      }
      if (r.status === 412 && !retried) return loadSims().then(function () { return saveSims(c, true); });
      simsState(r.data && r.data.error ? r.data.error : "Couldn't save.", true);
      return loadSims();
    }).catch(function () {
      simPick.busy = false;
      simsState("Couldn't reach the app. Nothing was saved.", true);
      if (simPick.choices) showSims(simPick.choices);
    });
  }

  var simsTimer = null;
  function simsState(text, fault) {
    var s = $("sims-state");
    clearTimeout(simsTimer);
    s.textContent = text || "";
    s.setAttribute("data-kind", fault ? "fault" : "info");
    if (text === "Saved") simsTimer = setTimeout(function () { s.textContent = ""; }, 2000);
  }

  SIM_KEYS.forEach(function (k) {
    simBox(k).addEventListener("change", function () {
      var c = {};
      SIM_KEYS.forEach(function (key) { c[key] = simBox(key).checked; });
      if (!c.msfs && !c.xplane) { simBox(k).checked = true; simsState("Keep at least one sim.", true); return; }
      saveSims(c);
    });
  });

  // --- Phones on this network ------------------------------------------------------------------
  // One switch, saved to settings.json's web.lan: the app listens on the network too, and phones there get this page
  // to pick tools and work the encoders (not to change the setup). With it on, the addresses to open on a phone. Saving restarts the app's web server, so the reply can
  // be lost on the way: then the page asks again a moment later rather than reporting a failure.
  var lan = { etag: null, busy: false };

  function showLan(d) {
    $("lan-on").checked = !!d.enabled;
    $("lan-where").hidden = !d.enabled;
    var list = $("lan-addresses");
    list.textContent = "";
    (d.addresses || []).forEach(function (a) {
      list.appendChild(el("li", {}, [el("a", { href: a, text: a.replace(/^http:\/\//, "").replace(/\/$/, ""), target: "_blank", rel: "noopener" })]));
    });
    $("lan-open").textContent = (d.addresses || []).length
      ? "On a phone on the same Wi-Fi, open" + (d.addresses.length > 1 ? " one of:" : ":")
      : "No network address found: is this computer on Wi-Fi or Ethernet?";
    $("lan").disabled = false;
  }

  function loadLan() {
    if (PANEL || REMOTE) return Promise.resolve();
    return request("GET", "/api/settings/lan").then(function (r) {
      if (!r.ok || !r.data) return;
      lan.etag = r.data.etag;
      if (!lan.busy) showLan(r.data);
    }).catch(function () {});
  }

  var lanTimer = null;
  function lanState(text, fault) {
    var s = $("lan-state");
    clearTimeout(lanTimer);
    s.textContent = text || "";
    s.setAttribute("data-kind", fault ? "fault" : "info");
    if (text === "Saved") lanTimer = setTimeout(function () { s.textContent = ""; }, 2000);
  }

  $("lan-on").addEventListener("change", function () {
    var on = $("lan-on").checked;
    $("lan-where").hidden = !on;
    lan.busy = true;
    lanState("Saving...");
    request("PUT", "/api/settings/lan", { enabled: on }, lan.etag ? { "If-Match": lan.etag } : {}).then(function (r) {
      lan.busy = false;
      if (r.ok) { lan.etag = r.data.lan.etag; showLan(r.data.lan); lanState("Saved"); return; }
      lanState(r.data && r.data.error ? r.data.error : "Couldn't save.", true);
      return loadLan();
    }).catch(function () {
      // The web server restarting under the reply: look again once it's back.
      setTimeout(function () {
        lan.busy = false;
        loadLan().then(function () { var ok = $("lan-on").checked === on; lanState(ok ? "Saved" : "Couldn't save.", !ok); });
      }, 1500);
    });
  });

  // --- Sound -----------------------------------------------------------------------------------
  // Four checkboxes saved to settings.json's "audio"; Mute is all four off. Unticking Mute brings back what was on
  // before it was ticked (remembered in this browser), or the shipped choice (tone and tool name).
  var SOUND_KEYS = ["tones", "speakTool", "speakActive", "speakStandby"];
  var SOUND_DEFAULT = { tones: true, speakTool: true, speakActive: false, speakStandby: false };
  var sound = { etag: null, choices: null, busy: false };

  function soundBox(key) { return document.querySelector('.sound input[data-sound="' + key + '"]'); }
  function soundMuted(c) { return SOUND_KEYS.every(function (k) { return !c[k]; }); }

  function showSound(c) {
    sound.choices = c;
    SOUND_KEYS.forEach(function (k) { soundBox(k).checked = !!c[k]; });
    $("sound-mute").checked = soundMuted(c);
    $("sound").disabled = false;
  }

  function rememberUnmuted(c) {
    if (soundMuted(c)) return;
    try { localStorage.setItem("clikstp.sound", JSON.stringify(c)); } catch (e) { /* private window: no memory */ }
  }

  function unmutedChoice() {
    try {
      var c = JSON.parse(localStorage.getItem("clikstp.sound") || "null");
      if (c && !soundMuted(c)) return c;
    } catch (e) { /* nothing saved, or storage blocked */ }
    return SOUND_DEFAULT;
  }

  function loadSound() {
    if (PANEL || REMOTE) return Promise.resolve();
    return request("GET", "/api/settings/audio").then(function (r) {
      if (!r.ok || !r.data) return;
      sound.etag = r.data.etag;
      if (!sound.busy) { showSound(r.data); rememberUnmuted(r.data); }
    }).catch(function () { /* offline: the boxes stay as they were */ });
  }

  function saveSound(c, retried) {
    showSound(c);   // at once: the boxes follow the click, the save catches up
    sound.busy = true;
    soundState("Saving...");
    var body = {};
    SOUND_KEYS.forEach(function (k) { body[k] = !!c[k]; });
    return request("PUT", "/api/settings/audio", body, sound.etag ? { "If-Match": sound.etag } : {}).then(function (r) {
      sound.busy = false;
      if (r.ok) {
        sound.etag = r.data.audio.etag;
        showSound(r.data.audio);
        rememberUnmuted(r.data.audio);
        soundState("Saved");
        return;
      }
      // settings.json changed under us (a hand edit): read its version and apply the click to that, once.
      if (r.status === 412 && !retried) return loadSound().then(function () { return saveSound(c, true); });
      soundState(r.data && r.data.error ? r.data.error : "Couldn't save.", true);
      return loadSound();
    }).catch(function () {
      sound.busy = false;
      soundState("Couldn't reach the app. Nothing was saved.", true);
      if (sound.choices) showSound(sound.choices);
    });
  }

  var soundTimer = null;
  function soundState(text, fault) {
    var s = $("sound-state");
    clearTimeout(soundTimer);
    s.textContent = text || "";
    s.setAttribute("data-kind", fault ? "fault" : "info");
    if (text === "Saved") soundTimer = setTimeout(function () { s.textContent = ""; }, 2000);
  }

  SOUND_KEYS.forEach(function (k) {
    soundBox(k).addEventListener("change", function () {
      var c = {};
      SOUND_KEYS.forEach(function (key) { c[key] = soundBox(key).checked; });
      saveSound(c);
    });
  });

  $("sound-mute").addEventListener("change", function () {
    if (this.checked) {
      if (sound.choices) rememberUnmuted(sound.choices);
      saveSound({ tones: false, speakTool: false, speakActive: false, speakStandby: false });
    } else {
      saveSound(unmutedChoice());
    }
  });

  // A hand edit of settings.json shows up when you come back to the page.
  document.addEventListener("visibilitychange", function () { if (!document.hidden && state.connected) { loadSound(); loadSims(); loadLan(); } });

  var savedTimer = null;
  function saved(text, fault) {
    var s = $("save-state");
    clearTimeout(savedTimer);
    s.textContent = text || "";
    s.setAttribute("data-kind", fault ? "fault" : "info");
    if (text === "Saved") savedTimer = setTimeout(function () { s.textContent = ""; }, 2500);
  }

  // --- Live updates -----------------------------------------------------------------------------

  function onStatus(s) {
    var first = !state.connected;
    state.status = s;
    state.connected = true;
    renderStatus();
    if (first) { loadLayout(); loadSound(); loadSims(); loadLan(); }
    else refreshLayoutIfChanged();
  }

  function onTool(t) {
    if (!state.status) return;
    state.status.tool = t;
    state.readout = t.readout;
    showScreen(t, t.readout);
    renderTools();
  }

  function onReadout(r) {
    if (!state.status || !state.status.tool || state.status.tool.id !== r.tool) return;
    state.readout = r.text;
    state.status.tool.readout = r.text;
    $("oled-1").textContent = padText(r.text);
    var cell = document.querySelector('.tool[data-current="true"] .readout');
    if (cell) cell.textContent = r.text;
    else renderTools();
  }

  var logLimit = 200;
  function onLog(line) {
    var list = $("log");
    var atBottom = list.scrollTop + list.clientHeight >= list.scrollHeight - 4;
    var t = new Date(line.time);
    var hhmmss = isNaN(t) ? "" : t.toTimeString().slice(0, 8);
    list.appendChild(el("li", { class: line.level }, [el("time", { datetime: line.time, text: hhmmss }), document.createTextNode(line.text)]));
    while (list.children.length > logLimit) list.removeChild(list.firstChild);
    if (atBottom) list.scrollTop = list.scrollHeight;
  }

  function offline() {
    if (!state.connected) return;
    state.connected = false;
    renderStatus();
  }

  function listen() {
    if (FORCE_POLL || typeof EventSource === "undefined") return poll();
    var source = new EventSource(API + "/api/events");
    // Some embedded browsers have EventSource but never deliver: with no status in 6 seconds, ask once a second instead.
    var watchdog = setTimeout(function () {
      if (state.status) return;
      source.close();
      poll();
    }, 6000);
    source.addEventListener("status", function () { clearTimeout(watchdog); });
    source.addEventListener("status", function (e) { onStatus(JSON.parse(e.data)); });
    source.addEventListener("tool", function (e) { onTool(JSON.parse(e.data)); });
    source.addEventListener("readout", function (e) { onReadout(JSON.parse(e.data)); });
    source.addEventListener("log", function (e) { onLog(JSON.parse(e.data)); });
    source.addEventListener("learn", function (e) { if (window.CLIKSTP_EDITOR) window.CLIKSTP_EDITOR.onLearn(JSON.parse(e.data)); });
    // EventSource reconnects by itself; each reconnect starts with a fresh status.
    source.onerror = offline;
  }

  // For a host without EventSource: ask once a second.
  function poll() {
    function tick() {
      request("GET", "/api/status").then(function (r) {
        if (r.ok) onStatus(r.data); else offline();
      }).catch(offline).then(function () { setTimeout(tick, 1000); });
    }
    tick();
  }

  function loadLog() {
    if (REMOTE) return;   // not shown on another device
    request("GET", "/api/log").then(function (r) {
      if (r.ok) r.data.forEach(onLog);
    }).catch(function () {});
  }

  // --- Wiring -----------------------------------------------------------------------------------

  // The encoder buttons. A turn (‹ › − +) goes on the press, not the click, so a tap answers at once (no waiting
  // for the browser to rule out a double-tap), and holding it keeps turning, like spinning the knob: one click, a
  // pause, then about 11 a second. Clicks that pile up while a request is on its way go together in the next one
  // ("count"), so letting go stops it at once instead of leaving a queue of turns behind. A knob's press is one press.
  // From the keyboard (Enter, Space) the button's click does it, once per press.
  var HOLD_DELAY = 380, HOLD_EVERY = 90;

  function encoderButton(button, control, action) {
    var timer = null, pending = 0, inFlight = false, pointer = null;
    var turns = action === "cw" || action === "ccw";

    function flush() {
      if (inFlight || !pending) return;
      var n = pending;
      pending = 0;
      inFlight = true;
      post("/api/input", { control: control, action: action, count: n }).then(function () { inFlight = false; flush(); });
    }
    function tick() { pending++; flush(); }
    function stop() {
      clearTimeout(timer);
      clearInterval(timer);
      timer = null;
      pointer = null;
      button.classList.remove("held");
    }

    function start(e, id) {
      if (button.disabled || timer !== null || (e.button !== undefined && e.button !== 0)) return;
      e.preventDefault();   // no focus ring flash, text selection or long-press menu
      pointer = id;
      button.classList.add("held");
      tick();
      if (turns) timer = setTimeout(function () { timer = setInterval(tick, HOLD_EVERY); }, HOLD_DELAY);
    }

    if (window.PointerEvent) {
      button.addEventListener("pointerdown", function (e) {
        start(e, e.pointerId);
        try { button.setPointerCapture(e.pointerId); } catch (err) { /* the release still reaches the button */ }
      });
      ["pointerup", "pointercancel", "lostpointercapture"].forEach(function (type) {
        button.addEventListener(type, function (e) { if (pointer === null || e.pointerId === pointer) stop(); });
      });
    } else {
      // A browser without pointer events (an older panel host): the mouse, and touch.
      button.addEventListener("mousedown", function (e) { start(e, "mouse"); });
      button.addEventListener("touchstart", function (e) { start(e, "touch"); });
      ["mouseup", "mouseleave", "touchend", "touchcancel"].forEach(function (type) { button.addEventListener(type, stop); });
    }
    // Belts and braces: switching away mid-hold never leaves it turning.
    window.addEventListener("blur", stop);
    document.addEventListener("visibilitychange", function () { if (document.hidden) stop(); });
    button.addEventListener("contextmenu", function (e) { e.preventDefault(); });
    // A click from a pointer was already sent on the press; one from the keyboard (detail 0) wasn't.
    button.addEventListener("click", function (e) { if (e.detail === 0) tick(); });
  }

  var encoders = document.querySelectorAll(".encoder");
  for (var i = 0; i < encoders.length; i++) {
    var buttons = encoders[i].querySelectorAll("button[data-action]");
    for (var b = 0; b < buttons.length; b++)
      encoderButton(buttons[b], encoders[i].getAttribute("data-control"), buttons[b].getAttribute("data-action"));
  }

  // Remember whether the log is open, per browser. Storage can be missing or refuse (private windows, panels).
  var logBox = $("log-box");
  try { logBox.open = localStorage.getItem("clikstp.logOpen") === "1"; } catch (e) {}
  logBox.addEventListener("toggle", function () {
    try { localStorage.setItem("clikstp.logOpen", logBox.open ? "1" : "0"); } catch (e) {}
    if (logBox.open) { var l = $("log"); l.scrollTop = l.scrollHeight; }
  });

  if (REMOTE) $("tools-lede").textContent = "Tap a tool to select it, as the big encoder would; drag it by its grip (or use its arrows) to change the order. Which tools show, and settings, are changed on the computer running CLIKSTP.";

  $("reset-order").addEventListener("click", function () {
    if (state.layout) saveLayout([]);
  });
  $("new-tool").addEventListener("click", function () { if (window.CLIKSTP_EDITOR) window.CLIKSTP_EDITOR.open(null, { layer: state.toolTab }); });   // on the FD tab, an FD tool

  // In the MSFS toolbar panel the page sits in the panel's frame, which owns the window; ask it to close.
  // (The panel's shell checks the message comes from this app before acting on it.)
  if (PANEL && window.parent && window.parent !== window) {
    // The panel's shell greets the page once it's loaded. No greeting means an older panel package is installed
    // (rebuild it, copy it to Community, restart the sim) or messages don't pass between them.
    var greeted = false;
    window.addEventListener("message", function (e) {
      if (!e.data || e.data.clikstp !== "hello" || greeted) return;
      greeted = true;
      request("GET", "/api/panel/log?m=" + encodeURIComponent("the page heard from panel shell " + e.data.shell)).catch(function () {});
    });
    setTimeout(function () {
      if (!greeted) request("GET", "/api/panel/log?m=" + encodeURIComponent(
        "no hello from the panel shell: an older panel package is installed (rebuild, copy to Community, restart the sim), or messages don't pass")).catch(function () {});
    }, 8000);

    var closeButton = $("panel-close");
    closeButton.hidden = false;
    closeButton.addEventListener("click", function () {
      // Note it in the app's log too: if the panel doesn't close, the log shows whether this end of it happened.
      request("GET", "/api/panel/log?m=" + encodeURIComponent("close pressed in the page; asking the panel")).catch(function () {});
      try { window.parent.postMessage({ clikstp: "close" }, "*"); }
      catch (e) { request("GET", "/api/panel/log?m=" + encodeURIComponent("postMessage failed: " + e)).catch(function () {}); }
    });
  }

  // What editor.js needs from this file.
  window.CLIKSTP = { API: API, request: request, el: el, $: $, state: state, loadLayout: loadLayout, padText: padText };

  showScreen(null, "");
  renderStatus();
  renderTools();
  loadLog();
  listen();
})();
