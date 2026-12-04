// CLIKSTP Explorer: browse the loaded aircraft's input events and L-vars (MSFS) or X-Plane's commands and datarefs,
// see what changes, set values, run commands, fire any action, and watch sim values. Plain script, ES2017, no
// libraries. Polls only while the page is visible.
(function () {
  "use strict";

  var API = window.CLIKSTP_API || (/^https?:$/.test(location.protocol) ? "" : "http://127.0.0.1:8780");
  var MAX_ROWS = 400;          // rows drawn at once; filter to see the rest
  var RECENT_MS = 10000;       // "changed recently"
  var FLASH_MS = 3000;         // how long a changed value stays highlighted

  var state = {
    tab: "inputs",
    inputs: [], lvars: [],      // [{ name, type?, value }]
    changedAt: {},              // "inputs:NAME" -> time it last changed
    lvarsWhy: null,
    open: null,                 // the expanded row's name
    cells: {},                  // name -> value cell, for the rows on screen
    watch: load("clikstp.watch", []),
    history: load("clikstp.fireHistory", []),
    sim: null,
    xp: false,                  // X-Plane is the connected sim: the tabs are Commands and Datarefs
    listAt: { inputs: 0, lvars: 0 },   // X-Plane: when each list was last fetched (they're big; every 10 s is plenty)
  };
  var XP_LIST_MS = 10000;
  var XP_MAX_VALUES = 300;      // dataref values read per poll: the rows on screen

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

  function load(key, fallback) {
    try { var v = JSON.parse(localStorage.getItem(key)); return Array.isArray(v) ? v : fallback; } catch (e) { return fallback; }
  }
  function keep(key, value) { try { localStorage.setItem(key, JSON.stringify(value)); } catch (e) {} }

  function request(method, path, body) {
    var init = { method: method, headers: {} };
    if (body !== undefined) { init.body = JSON.stringify(body); init.headers["Content-Type"] = "application/json"; }
    return fetch(API + path, init).then(function (r) {
      return r.text().then(function (t) {
        var data = null;
        try { data = t ? JSON.parse(t) : null; } catch (e) {}
        return { ok: r.ok, status: r.status, data: data };
      });
    });
  }

  function num(v) {
    if (v === null || v === undefined) return "";
    var r = Math.round(v * 1e6) / 1e6;
    return String(r);
  }

  // --- Polling (only while visible) ------------------------------------------------------------

  function loop(fn, every) {
    var busy = false;
    function tick() {
      if (document.hidden || busy) { setTimeout(tick, every); return; }
      busy = true;
      Promise.resolve(fn()).catch(function () {}).then(function () { busy = false; setTimeout(tick, every); });
    }
    tick();
  }

  function pollStatus() {
    return request("GET", "/api/status").then(function (r) {
      if (!r.ok) throw new Error();
      state.sim = r.data.sim;
      var xp = r.data.sim.connected && /^X-Plane/.test(r.data.sim.name);
      if (xp !== state.xp) setMode(xp);
      light("ann-sim", r.data.sim.connected);
      $("ann-sim").title = r.data.sim.name;
      $("ann-bridge").hidden = xp;
      light("ann-bridge", !!r.data.sim.bridge, r.data.sim.connected && !r.data.sim.bridge);
      aircraftLine();
    }).catch(function () {
      state.sim = null;
      light("ann-sim", false); light("ann-bridge", false);
      $("aircraft-line").textContent = "Can't reach the CLIKSTP app. Is it running? This page reconnects on its own.";
    });
  }

  function light(id, on, fault) { $(id).setAttribute("data-state", fault ? "fault" : on ? "on" : "off"); }

  function aircraftLine() {
    var s = state.sim;
    if (!s) return;
    if (!s.connected) { $("aircraft-line").textContent = "Awaiting sim connection (" + s.name + "). Load a flight to see its variables."; return; }
    var name = s.aircraft ? String(s.aircraft).split(/[\\/]/).filter(function (p) { return p && !/\.(cfg|flt|air|acf)$/i.test(p); }).pop() : "No aircraft loaded";
    $("aircraft-line").textContent = state.xp
      ? name + ": " + state.inputs.length + " commands, " + state.lvars.length + " datarefs (X-Plane's and the aircraft's)."
      : name + ": " + state.inputs.length + " input events" + (state.lvarsWhy ? "" : state.lvars.length ? ", " + state.lvars.length + " L-vars" : "") + ".";
    $("aircraft-line").title = s.aircraft || "";
  }

  function pollInputs() {
    if (state.tab !== "inputs") return null;
    if (state.xp) {
      if (state.inputs.length && Date.now() - state.listAt.inputs < XP_LIST_MS) return null;
      return request("GET", "/api/explore/commands").then(function (r) {
        if (!r.ok || !state.xp) return;
        state.listAt.inputs = Date.now();
        merge("inputs", r.data.commands.map(function (c) { return { name: c.name, desc: c.description || "", value: null }; }));
        hint(r.data.connected ? null : "X-Plane isn't connected.");
      });
    }
    return request("GET", "/api/explore/inputs").then(function (r) {
      if (!r.ok) return;
      merge("inputs", r.data.inputs.map(function (i) { return { name: i.name, type: i.type, value: i.value }; }));
      hint(r.data.connected ? (r.data.inputs.length ? null : "The aircraft hasn't reported its input events yet.") : "Simulator not available.");
    });
  }

  function pollLVars() {
    if (state.tab !== "lvars") return null;
    if (state.xp) {
      if (state.lvars.length && Date.now() - state.listAt.lvars < XP_LIST_MS) return null;
      return request("GET", "/api/explore/datarefs").then(function (r) {
        if (!r.ok || !state.xp) return;
        state.listAt.lvars = Date.now();
        var old = {};
        state.lvars.forEach(function (v) { old[v.name] = v; });
        // Names only: values come for the rows on screen (pollValues), so keep the ones already read.
        merge("lvars", r.data.datarefs.map(function (d) {
          var was = old[d.name];
          return { name: d.name, type: d.type || "", value: was ? was.value : undefined, text: was ? was.text : undefined };
        }));
        hint(r.data.connected ? null : "X-Plane isn't connected.");
      });
    }
    return request("GET", "/api/explore/lvars").then(function (r) {
      if (!r.ok) return;
      state.lvarsWhy = r.data.available ? null : r.data.why;
      merge("lvars", r.data.lvars.map(function (l) { return { name: l.name, value: l.value }; }));
      hint(state.lvarsWhy);
    });
  }

  // X-Plane: the values of the datarefs that match the filter (the first 300), once a second.
  function pollValues() {
    if (!state.xp || state.tab !== "lvars" || !state.lvars.length) return null;
    var names = byName().slice(0, XP_MAX_VALUES).map(function (v) { return v.name; });
    if (!names.length) return null;
    return request("POST", "/api/explore/datarefs/values", { names: names }).then(function (r) {
      if (!r.ok || !state.xp) return;
      var index = {};
      state.lvars.forEach(function (v) { index[v.name] = v; });
      var now = Date.now();
      r.data.forEach(function (d) {
        var v = index[d.name];
        if (!v) return;
        var value = d.values ? (d.values.length === 1 ? d.values[0] : d.values.slice()) : null;
        var text = d.text === null || d.text === undefined ? undefined : d.text;
        if (value === null && text === undefined) return;   // not reported yet
        var before = show(v);
        v.value = value; v.text = text;
        if (v.seen && show(v) !== before) state.changedAt["lvars:" + v.name] = now;
        v.seen = true;
      });
      if ($("changed-only").checked && !editing()) renderRows(); else updateValues();
    });
  }

  // New values in: note what changed, redraw the list if the set of names changed, else just the values.
  function merge(kind, fresh) {
    var old = {};
    state[kind].forEach(function (v) { old[v.name] = v; });
    var now = Date.now(), namesChanged = fresh.length !== state[kind].length;
    fresh.forEach(function (v) {
      var was = old[v.name];
      if (!was) { namesChanged = true; return; }
      if (show(was) !== show(v) && state[kind].length && !state.xp) state.changedAt[kind + ":" + v.name] = now;
    });
    state[kind] = fresh;
    $("count-" + kind).textContent = fresh.length ? String(fresh.length) : "";
    aircraftLine();
    if (kind !== state.tab) return;
    if ((namesChanged || $("changed-only").checked) && !editing()) renderRows();
    else updateValues();
  }

  function hint(text) {
    var h = $("browse-hint");
    h.hidden = !text;
    h.textContent = text || "";
  }

  // --- The table ------------------------------------------------------------------------------

  // The rows whose name (or, for a command, description) has every word of the filter.
  function byName() {
    var words = $("filter").value.trim().toUpperCase().split(/\s+/).filter(function (w) { return w; });
    return state[state.tab].filter(function (v) {
      var n = (v.name + " " + (v.desc || "")).toUpperCase();
      return words.every(function (w) { return n.indexOf(w) >= 0; });
    });
  }

  function visible() {
    var recentOnly = $("changed-only").checked && !commandsTab(), now = Date.now(), kind = state.tab;
    return byName().filter(function (v) {
      return !recentOnly || now - (state.changedAt[kind + ":" + v.name] || 0) < RECENT_MS;
    });
  }

  function commandsTab() { return state.xp && state.tab === "inputs"; }

  function renderRows() {
    var body = $("rows");
    var list = visible();
    if (recentFirst()) list.sort(function (a, b) { return changed(b) - changed(a); });
    body.textContent = "";
    state.cells = {};
    $("table").setAttribute("data-kind", state.xp ? (state.tab === "inputs" ? "commands" : "datarefs") : state.tab);
    list.slice(0, MAX_ROWS).forEach(function (v) {
      var value = el("td", { class: "col-value mono" });
      showValue(value, v);
      state.cells[v.name] = value;
      var row = el("tr", { class: "var", tabindex: "0", "aria-expanded": state.open === v.name ? "true" : "false" }, [
        el("td", { class: "mono name", text: v.name }),
        el("td", { class: "col-type", text: commandsTab() ? v.desc : v.type ? v.type.toLowerCase() : "" }),
        value,
      ]);
      row.addEventListener("click", function () { toggleRow(v.name); });
      row.addEventListener("keydown", function (e) { if (e.key === "Enter" || e.key === " ") { e.preventDefault(); toggleRow(v.name); } });
      body.appendChild(row);
      if (state.open === v.name) body.appendChild(detailRow(v));
    });
    var total = state[state.tab].length;
    $("showing").textContent = !total ? "" : list.length > MAX_ROWS
      ? "Showing " + MAX_ROWS + " of " + list.length + " matches. Filter to narrow."
      : list.length === total ? total + " in all" : list.length + " of " + total;
    if (!list.length && total) body.appendChild(el("tr", { class: "empty" }, [el("td", { colspan: "3",
      text: $("changed-only").checked ? "Nothing has changed in the last 10 seconds. Work a control in the cockpit." : "Nothing matches the filter." })]));
  }

  // Don't rebuild the table under someone typing a value into an open row.
  function editing() {
    var a = document.activeElement;
    return !!(a && a.closest && a.closest(".detail") && a.tagName === "INPUT");
  }

  // A row's latest value (the lists are replaced on every poll).
  function latest(name) {
    var found = null;
    state[state.tab].forEach(function (v) { if (v.name === name) found = v; });
    return found ? found.value : null;
  }

  function recentFirst() { return $("changed-only").checked; }
  function changed(v) { return state.changedAt[state.tab + ":" + v.name] || 0; }

  function updateValues() {
    state[state.tab].forEach(function (v) {
      var cell = state.cells[v.name];
      if (cell) showValue(cell, v);
    });
    // The open row's value box follows the live value, unless you're typing in it.
    var box = $("rows").querySelector(".detail input");
    if (box && !state.xp && document.activeElement !== box && state.open !== null) {
      var now = latest(state.open);
      if (now !== null && now !== undefined && box.value !== num(now)) box.value = num(now);
    }
  }

  // A value as one line of text: a number, an array "[0.5, 1, ...]", X-Plane text, or "?" before it's known.
  function show(v) {
    if (!v) return "";
    if (commandsTab() || v.desc !== undefined) return "";
    if (v.text !== undefined && v.text !== null) return "\u201c" + v.text + "\u201d";
    if (Array.isArray(v.value)) {
      var shown = v.value.slice(0, 8).map(num).join(", ");
      return "[" + shown + (v.value.length > 8 ? ", \u2026 (" + v.value.length + ")" : "") + "]";
    }
    return v.value === null || v.value === undefined ? (v.type === "STRING" ? "text" : "?") : num(v.value);
  }

  function showValue(cell, v) {
    var text = show(v);
    if (cell.textContent !== text) cell.textContent = text;
    var recent = Date.now() - changed(v) < FLASH_MS;
    cell.setAttribute("data-changed", recent ? "true" : "false");
  }

  function toggleRow(name) {
    state.open = state.open === name ? null : name;
    renderRows();
    var input = $("rows").querySelector(".detail input");
    if (input) input.focus();
  }

  // X-Plane command: run it once, hold it down while the button is held, or copy the action.
  function commandDetail(v) {
    var box = el("div", { class: "detail" });
    var result = el("span", { class: "result", role: "status" });
    if (v.desc) box.appendChild(el("p", { class: "help", text: v.desc }));
    var run = el("button", { type: "button", class: "quiet small", text: "Run" });
    run.addEventListener("click", function () { fire("cmd:" + v.name, result); });
    var hold = el("button", { type: "button", class: "quiet small", text: "Hold", title: "Held down while you hold the button (cmd-begin / cmd-end)" });
    var held = false;
    function down(e) { if (e) e.preventDefault(); if (held) return; held = true; fire("cmd-begin:" + v.name, result); }
    function up() { if (!held) return; held = false; fire("cmd-end:" + v.name, result); }
    hold.addEventListener("pointerdown", down);
    hold.addEventListener("pointerup", up);
    hold.addEventListener("pointerleave", up);
    hold.addEventListener("keydown", function (e) { if (e.key === " " || e.key === "Enter") down(e); });
    hold.addEventListener("keyup", function (e) { if (e.key === " " || e.key === "Enter") up(); });
    var copy = el("button", { type: "button", class: "quiet small", text: "Copy action" });
    copy.addEventListener("click", function () { copyText("cmd:" + v.name, result); });
    box.appendChild(el("div", { class: "detail-row" }, [run, hold, copy, result]));
    return el("tr", { class: "detail-tr" }, [el("td", { colspan: "3" }, [box])]);
  }

  // X-Plane dataref: set (an element of) it, toggle or step it, copy the action.
  function datarefDetail(v) {
    var box = el("div", { class: "detail" });
    var result = el("span", { class: "result", role: "status" });
    if (v.type === "data") {
      box.appendChild(el("p", { class: "help", text: "A text dataref: it can't be set from here." }));
      return el("tr", { class: "detail-tr" }, [el("td", { colspan: "3" }, [box])]);
    }
    var isArray = /_array$/.test(v.type || "") || Array.isArray(v.value);
    var element = el("input", { type: "number", class: "mono element", min: "0", step: "1", value: "0", "aria-label": "Array element" });
    function at() { return isArray ? Math.max(0, parseInt(element.value, 10) || 0) : -1; }
    function target() { return v.name + (isArray ? "[" + at() + "]" : ""); }
    function current() {
      var x = latestValue(v.name);
      if (Array.isArray(x)) return x[at()] === undefined ? null : x[at()];
      return x;
    }
    var input = el("input", { type: "text", class: "mono", "aria-label": "New value for " + v.name, spellcheck: "false" });
    input.value = num(current());
    element.addEventListener("input", function () { input.value = num(current()); });
    function setTo(x) { fire("dref:" + target() + "=" + x, result); }
    var set = el("button", { type: "button", class: "quiet small", text: "Set" });
    set.addEventListener("click", function () { setTo(input.value.trim()); });
    input.addEventListener("keydown", function (e) { if (e.key === "Enter") setTo(input.value.trim()); });
    var toggle = el("button", { type: "button", class: "quiet small", text: "Toggle" });
    toggle.addEventListener("click", function () { fire("dref-toggle:" + target(), result); });
    var c = current();
    var step = c !== null && c !== undefined && Math.abs(c) < 1 && c !== 0 && Math.round(c) !== c ? 0.05 : 1;
    var downB = el("button", { type: "button", class: "quiet small", text: "\u2212" + num(step), "aria-label": "Step down by " + num(step) });
    var upB = el("button", { type: "button", class: "quiet small", text: "+" + num(step), "aria-label": "Step up by " + num(step) });
    downB.addEventListener("click", function () { setTo(num((current() || 0) - step)); });
    upB.addEventListener("click", function () { setTo(num((current() || 0) + step)); });
    var copy = el("button", { type: "button", class: "quiet small", text: "Copy action" });
    copy.addEventListener("click", function () { copyText("dref:" + target() + "=" + input.value.trim(), result); });
    var parts = isArray ? [el("label", { class: "element-label", text: "Element" }), element] : [];
    box.appendChild(el("div", { class: "detail-row" }, parts.concat([input, set, toggle, downB, upB, copy, result])));
    box.appendChild(el("p", { class: "help", text: "For a tool: dref-step:" + target() + "=0.1 nudges a level, dref-toggle:" + target() + " flips a switch." }));
    return el("tr", { class: "detail-tr" }, [el("td", { colspan: "3" }, [box])]);
  }

  function latestValue(name) {
    var found;
    state.lvars.forEach(function (v) { if (v.name === name) found = v.value; });
    return found;
  }

  // The expanded row: set the value, toggle or step it, copy the action.
  function detailRow(v) {
    if (state.xp) return state.tab === "inputs" ? commandDetail(v) : datarefDetail(v);
    var lvar = state.tab === "lvars";
    var prefix = lvar ? "lvar:" : "input:";
    var isText = v.type === "STRING";
    var box = el("div", { class: "detail" });
    var result = el("span", { class: "result", role: "status" });

    if (isText) {
      box.appendChild(el("p", { class: "help", text: "A text input event: it can't be set from here." }));
    } else {
      var input = el("input", { type: "text", class: "mono", value: num(v.value), "aria-label": "New value for " + v.name, spellcheck: "false" });
      input.value = num(v.value);
      var set = el("button", { type: "button", class: "quiet small", text: "Set" });
      function setTo(x) { fire(prefix + v.name + "=" + x, result); }
      set.addEventListener("click", function () { setTo(input.value.trim()); });
      input.addEventListener("keydown", function (e) { if (e.key === "Enter") setTo(input.value.trim()); });
      var parts = [input, set];

      if (v.value === 0 || v.value === 1) {
        var toggle = el("button", { type: "button", class: "quiet small", text: "Toggle" });
        toggle.addEventListener("click", function () { setTo(latest(v.name) === 1 ? 0 : 1); });
        parts.push(toggle);
      }
      // A level between 0 and 1 (a dimmer) steps by 0.05; whole numbers (switches, selectors) and the rest by 1.
      var step = v.value !== null && v.value !== undefined && Math.abs(v.value) < 1 && v.value !== 0 && Math.round(v.value) !== v.value ? 0.05 : 1;
      var down = el("button", { type: "button", class: "quiet small", text: "−" + num(step), "aria-label": "Step down by " + num(step) });
      var up = el("button", { type: "button", class: "quiet small", text: "+" + num(step), "aria-label": "Step up by " + num(step) });
      down.addEventListener("click", function () { setTo(num((latest(v.name) || 0) - step)); });
      up.addEventListener("click", function () { setTo(num((latest(v.name) || 0) + step)); });
      parts.push(down, up);

      var copy = el("button", { type: "button", class: "quiet small", text: "Copy action" });
      copy.title = "Copy " + prefix + v.name + "=" + num(v.value) + " for a tool";
      copy.addEventListener("click", function () { copyText(prefix + v.name + "=" + input.value.trim(), result); });
      parts.push(copy, result);
      box.appendChild(el("div", { class: "detail-row" }, parts));
      if (!lvar) box.appendChild(el("p", { class: "help",
        text: "A knob that always reads 0 (like a GPS knob) takes 1 for one click one way and -1 for the other." }));
    }
    return el("tr", { class: "detail-tr" }, [el("td", { colspan: "3" }, [box])]);
  }

  // --- Fire and watch -----------------------------------------------------------------------------

  function fire(action, resultEl) {
    resultEl.textContent = "Sending...";
    resultEl.removeAttribute("data-kind");
    return request("POST", "/api/actions/try", { action: action }).then(function (r) {
      var ok = r.ok;
      resultEl.textContent = ok ? "Sent: " + action : (r.data && r.data.error) || "Couldn't send it.";
      resultEl.setAttribute("data-kind", ok ? "ok" : "fault");
      return ok;
    }).catch(function () {
      resultEl.textContent = "Couldn't reach the app.";
      resultEl.setAttribute("data-kind", "fault");
      return false;
    });
  }

  function copyText(text, resultEl) {
    function done(ok) {
      resultEl.textContent = ok ? "Copied: " + text : "Copy didn't work here; select it from the box instead.";
      resultEl.setAttribute("data-kind", ok ? "ok" : "fault");
    }
    if (navigator.clipboard && navigator.clipboard.writeText) {
      navigator.clipboard.writeText(text).then(function () { done(true); }, function () { done(fallbackCopy(text)); });
    } else done(fallbackCopy(text));
  }

  function fallbackCopy(text) {
    var t = el("textarea", { class: "visually-hidden" });
    t.value = text;
    document.body.appendChild(t);
    t.select();
    var ok = false;
    try { ok = document.execCommand("copy"); } catch (e) {}
    document.body.removeChild(t);
    return ok;
  }

  function renderHistory() {
    var box = $("fire-history");
    box.textContent = "";
    state.history.forEach(function (a) {
      var b = el("button", { type: "button", class: "chip mono", text: a, title: "Put it back in the box" });
      b.addEventListener("click", function () { $("fire-input").value = a; $("fire-input").focus(); });
      box.appendChild(b);
    });
  }

  function renderWatch() {
    var list = $("watch-list");
    list.textContent = "";
    state.watch.forEach(function (w, i) {
      var remove = el("button", { type: "button", class: "remove", text: "×", "aria-label": "Stop watching " + w.expression });
      remove.addEventListener("click", function () { state.watch.splice(i, 1); keep("clikstp.watch", state.watch.map(strip)); renderWatch(); });
      var value = el("span", { class: "watch-value mono", "data-kind": w.error ? "fault" : "ok",
        text: w.error ? w.error : w.text ? w.text : w.value === undefined || w.value === null ? "..." : num(w.value) });
      list.appendChild(el("li", null, [el("code", { class: "watch-expr", text: w.expression }), value, remove]));
    });
  }

  function strip(w) { return { expression: w.expression }; }

  function pollWatch() {
    if (!state.watch.length) return null;
    var exprs = state.watch.map(function (w) { return w.expression; });
    return request("POST", "/api/explore/read", { expressions: exprs }).then(function (r) {
      if (!r.ok) return;
      r.data.forEach(function (res, i) {
        var w = state.watch[i];
        if (!w || w.expression !== res.expression) return;
        w.value = res.value; w.error = res.error; w.text = res.text;
      });
      renderWatch();
    });
  }

  // --- MSFS or X-Plane -----------------------------------------------------------------------------

  var LABELS = {
    msfs: { inputs: "Input events", lvars: "L-vars", type: "Type",
      fire: "Anything a tool can do, sent once: event:, input:, step:, lvar:, hvar:, bvar:, calc:.", firePh: "e.g. hvar:GTN750_HomePush",
      watch: "Read live, once a second: A: sim variables with a unit, L: variables, or calculator code in parentheses. Needs the bridge.",
      watchPh: "e.g. A:INDICATED ALTITUDE, feet", filterPh: "Filter by name, e.g. GNS430 or LIGHT" },
    xplane: { inputs: "Commands", lvars: "Datarefs", type: "Description",
      fire: "Anything a tool can do, sent once: cmd:, cmd-begin:, cmd-end:, dref:, dref-step:, dref-toggle:.", firePh: "e.g. cmd:sim/radios/com1_standy_flip",
      watch: "Read live, once a second: a dataref name, with [n] for one element of an array.",
      watchPh: "e.g. sim/cockpit2/gauges/indicators/altitude_ft_pilot", filterPh: "Filter by name or description, e.g. com1 or landing light" },
  };

  function setMode(xp) {
    state.xp = xp;
    state.inputs = []; state.lvars = []; state.changedAt = {}; state.open = null; state.lvarsWhy = null;
    state.listAt = { inputs: 0, lvars: 0 };
    var L = LABELS[xp ? "xplane" : "msfs"];
    $("tab-inputs").firstChild.nodeValue = L.inputs + " ";
    $("tab-lvars").firstChild.nodeValue = L.lvars + " ";
    $("count-inputs").textContent = ""; $("count-lvars").textContent = "";
    $("col-type-head").textContent = L.type;
    $("fire-help").textContent = L.fire; $("fire-input").placeholder = L.firePh;
    $("watch-help").textContent = L.watch; $("watch-input").placeholder = L.watchPh;
    $("filter").placeholder = L.filterPh;
    selectTab("inputs");
  }

  // --- Wiring -----------------------------------------------------------------------------------

  function selectTab(tab) {
    state.tab = tab;
    state.open = null;
    $("tab-inputs").setAttribute("aria-selected", tab === "inputs" ? "true" : "false");
    $("tab-lvars").setAttribute("aria-selected", tab === "lvars" ? "true" : "false");
    $("col-type-head").textContent = commandsTab() ? "Description" : "Type";
    $("changed-wrap").hidden = commandsTab();
    hint(tab === "lvars" ? state.lvarsWhy : null);
    renderRows();
    (tab === "inputs" ? pollInputs : pollLVars)();
  }

  $("tab-inputs").addEventListener("click", function () { selectTab("inputs"); });
  $("tab-lvars").addEventListener("click", function () { selectTab("lvars"); });
  var filterTimer = null;
  $("filter").addEventListener("input", function () { clearTimeout(filterTimer); filterTimer = setTimeout(renderRows, 120); });
  $("changed-only").addEventListener("change", renderRows);

  $("fire-form").addEventListener("submit", function (e) {
    e.preventDefault();
    var action = $("fire-input").value.trim();
    if (!action) return;
    fire(action, $("fire-result")).then(function (ok) {
      if (!ok) return;
      state.history = [action].concat(state.history.filter(function (a) { return a !== action; })).slice(0, 8);
      keep("clikstp.fireHistory", state.history);
      renderHistory();
    });
  });

  $("watch-form").addEventListener("submit", function (e) {
    e.preventDefault();
    var expr = $("watch-input").value.trim();
    if (!expr || state.watch.some(function (w) { return w.expression === expr; })) return;
    if (state.watch.length >= 20) { $("watch-input").setCustomValidity("Watch at most 20 values."); $("watch-input").reportValidity(); return; }
    state.watch.push({ expression: expr });
    keep("clikstp.watch", state.watch.map(strip));
    $("watch-input").value = "";
    renderWatch();
    pollWatch();
  });
  $("watch-input").addEventListener("input", function () { $("watch-input").setCustomValidity(""); });

  // Changed highlights fade even when no new values arrive.
  setInterval(function () { if (!document.hidden) { if ($("changed-only").checked && !editing()) renderRows(); else updateValues(); } }, 1000);

  renderHistory();
  renderWatch();
  renderRows();
  loop(pollStatus, 2000);
  loop(pollInputs, 1000);
  loop(pollLVars, 2000);
  loop(pollWatch, 1000);
  loop(pollValues, 1000);
})();
