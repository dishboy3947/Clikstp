// CLIKSTP tool editor and learn mode. Plain script, ES2017, no libraries (it has to run in an MSFS panel too).
// Edits one tool at a time and saves it into your tools.json through the API, which keeps the rest of the file
// (comments included) as it is. Fields the form doesn't show are kept as they were.
(function () {
  "use strict";

  var C = window.CLIKSTP;
  var el = C.el, $ = C.$, request = C.request;

  var SLOTS = [
    { key: "cw", label: "Turn right" },
    { key: "ccw", label: "Turn left" },
    { key: "press", label: "Press" },
    { key: "release", label: "Release" },
  ];
  var SIDES = [{ key: "left", label: "Left encoder" }, { key: "right", label: "Right encoder" }];
  var PAIR = { cw: "ccw", ccw: "cw", press: "release" };

  var meta = null;   // GET /api/editor: readouts, units, action syntax
  var ed = null;     // the tool being edited

  // --- Opening and closing ------------------------------------------------------------------

  // seed: for a new tool, fields to start from ({ layer: "fd" } from the FD tab).
  function open(id, seed) {
    var metaReady = meta ? Promise.resolve() : request("GET", "/api/editor").then(function (r) { if (r.ok) meta = r.data; });
    var toolReady = id === null
      ? Promise.resolve({ ok: true, data: { source: "new", etag: null, tool: { id: "", label: "", layer: seed && seed.layer === "fd" ? "fd" : undefined } } })
      : request("GET", "/api/tools/" + encodeURIComponent(id));
    Promise.all([metaReady, toolReady]).then(function (results) {
      var r = results[1];
      if (!r.ok) { alertLine(r.data && r.data.error ? r.data.error : "Couldn't read that tool."); return; }
      var tool = r.data.tool;
      var pages = tool.pages && tool.pages.length
        ? tool.pages.map(function (p) { return { left: copy(p.left), right: copy(p.right), extra: without(p, ["left", "right"]) }; })
        : [{ left: copy(tool.left), right: copy(tool.right), extra: {} }];
      ed = {
        create: id === null,
        source: r.data.source,
        etag: r.data.etag,
        original: tool,
        shipped: r.data.shipped,
        pages: pages,
        page: 0,
        dirty: false,
        discardArmed: false,
        learnAt: null,        // { page, side, slot } the learn panel is under
        learn: null,          // latest GET /api/learn
        checks: {},           // slot path -> check result
      };
      $("tools-view").hidden = true;
      $("editor").hidden = false;
      render();
      var first = $("editor").querySelector("input");
      if (first) first.focus();
    });
  }

  function close() {
    if (ed && ed.learnAt) request("POST", "/api/learn/stop").catch(function () {});
    ed = null;
    $("editor").hidden = true;
    $("editor").textContent = "";
    $("tools-view").hidden = false;
    C.loadLayout();
  }

  function alertLine(text) {
    var s = $("save-state");
    s.textContent = text;
    s.setAttribute("data-kind", "fault");
  }

  function copy(o) { return o ? JSON.parse(JSON.stringify(o)) : {}; }

  function without(o, keys) {
    var out = {};
    Object.keys(o || {}).forEach(function (k) { if (keys.indexOf(k) < 0) out[k] = o[k]; });
    return out;
  }

  // --- The form -----------------------------------------------------------------------------

  function render() {
    var root = $("editor");
    root.textContent = "";
    var t = ed.original;
    var title = ed.create ? "New tool" : "Edit " + (t.label || t.id);

    var back = el("button", { type: "button", class: "back", text: "Back to tools" });
    back.addEventListener("click", function () {
      if (ed.dirty && !ed.discardArmed) {
        ed.discardArmed = true;
        back.textContent = "Discard changes";
        status("You have unsaved changes. Press Discard changes to leave without saving.", true);
        return;
      }
      close();
    });

    root.appendChild(el("div", { class: "editor-head" }, [back, el("span", { class: "save-state", id: "editor-state", role: "status" })]));
    root.appendChild(el("h2", { class: "editor-title", text: title }));
    root.appendChild(el("p", { class: "lede", text: sourceLine() }));

    var fields = el("div", { class: "fields" });
    fields.appendChild(field("Name", input("label", t.label || "", { placeholder: "e.g. Cowl flaps" }), "What the voice and this page call it."));
    var idInput = input("id", t.id || "", { placeholder: "e.g. cowl-flaps", readonly: !ed.create, class: "mono" });
    fields.appendChild(field("Id", idInput, ed.create ? "Letters, digits, - and _. It can't be changed later." : "Fixed once a tool exists."));
    fields.appendChild(field("Screen text", input("display", t.display || "", { placeholder: "Same as the name", maxlength: "21" }),
      "What the pad's screen shows, if the name is too long: 21 characters at most."));
    fields.appendChild(field("Spoken as", input("speak", t.speak || "", { placeholder: "Same as the name" }),
      "How the voice should say it, when it reads the name badly (\"G N S four thirty\")."));
    fields.appendChild(field("Readout", readoutSelect(), "The sim value shown on the screen's second line while this tool is selected."));
    fields.appendChild(field("Pad layer", layerSelect(), "Which pad layer's big encoder visits it. The FD layer (double-tap or hold key 5) is " +
      "for autopilot and flight director tools: HDG, ALT, VS, the courses."));
    fields.appendChild(field("Unit", unitSelect(), null, "unit-help"));
    fields.appendChild(field("Needs", requiresBox(), "One per line. The tool is only offered when the aircraft has these input events. " +
      "!NAME means it must not have it; L:NAME==1 checks an L-var's value. X-Plane tools need nothing here: every command and dataref they use is checked."));
    fields.appendChild(field("Only in aircraft", aircraftBox(), "One per line; empty means every aircraft. Matched against the loaded aircraft's path " +
      "(X-Plane's .acf, MSFS's aircraft folder): text found anywhere in it, * as a wildcard, !text to leave an aircraft out.", "aircraft-help"));
    root.appendChild(fields);
    unitHelp();

    root.appendChild(el("h3", { class: "editor-sub", text: "Encoders" }));
    root.appendChild(pageTabs());
    var encoders = el("div", { class: "encoder-slots", id: "encoder-slots" });
    root.appendChild(encoders);
    renderSlots();

    var save = el("button", { type: "button", class: "primary", text: ed.create ? "Create tool" : "Save tool" });
    save.addEventListener("click", saveTool);
    var actions = [save];
    if (ed.source === "changed") {
      var revert = el("button", { type: "button", class: "quiet", text: "Go back to the shipped version" });
      revert.addEventListener("click", function () { removeTool("Back to the shipped version."); });
      actions.push(revert);
    }
    if (ed.source === "yours") {
      var del = el("button", { type: "button", class: "quiet danger", text: "Delete this tool" });
      del.addEventListener("click", function () {
        if (del.getAttribute("data-armed") !== "true") { del.setAttribute("data-armed", "true"); del.textContent = "Press again to delete"; return; }
        removeTool("Deleted.");
      });
      actions.push(del);
    }
    root.appendChild(el("div", { class: "editor-actions" }, actions));
    root.appendChild(syntaxHelp());
  }

  function sourceLine() {
    switch (ed.source) {
      case "shipped": return "This tool ships with the app. Saving puts your version in tools.json, and you can go back to the shipped one at any time.";
      case "changed": return "Your version in tools.json replaces the shipped one.";
      case "yours": return "Your own tool, defined in tools.json.";
      default: return "A tool of your own. Give it a name, an id, and at least one encoder action.";
    }
  }

  function field(label, control, help, helpId) {
    var id = "f-" + Math.random().toString(36).slice(2, 8);
    control.id = control.id || id;
    return el("div", { class: "field" }, [
      el("label", { for: control.id, text: label }),
      control,
      help || helpId ? el("p", { class: "help", text: help || "", id: helpId || null }) : null,
    ]);
  }

  function input(key, value, attrs) {
    var i = el("input", Object.assign({ type: "text", "data-field": key, autocomplete: "off", spellcheck: "false" }, attrs || {}));
    i.value = value;
    i.addEventListener("input", dirty);
    return i;
  }

  function readoutSelect() {
    var s = el("select", { "data-field": "readout" });
    s.appendChild(el("option", { value: "", text: "None" }));
    var names = meta ? meta.readouts.slice() : [];
    if (ed.original.readout && names.indexOf(ed.original.readout) < 0) names.push(ed.original.readout);
    names.forEach(function (n) { s.appendChild(el("option", { value: n, text: n })); });
    s.value = ed.original.readout || "";
    s.addEventListener("change", dirty);
    return s;
  }

  function layerSelect() {
    var s = el("select", { "data-field": "layer" });
    s.appendChild(el("option", { value: "", text: "Normal" }));
    s.appendChild(el("option", { value: "fd", text: "FD layer (key 5)" }));
    s.value = ed.original.layer === "fd" ? "fd" : "";
    s.addEventListener("change", dirty);
    return s;
  }

  function unitSelect() {
    var s = el("select", { "data-field": "unit" });
    s.appendChild(el("option", { value: "", text: "None: offered in every aircraft that meets Needs" }));
    (meta ? meta.units : []).forEach(function (u) { s.appendChild(el("option", { value: u.id, text: u.label + " (" + u.id + ")" })); });
    s.value = ed.original.unit || ed.original.keys || "";
    s.addEventListener("change", function () { dirty(); unitHelp(); recheckAll(); });
    return s;
  }

  function unitHelp() {
    var help = $("unit-help");
    if (!help) return;
    var u = currentUnit();
    help.textContent = u
      ? "Offered only while the aircraft's " + u.label + " is fitted and switched on. Actions can use " +
        u.placeholders.map(function (p) { return "{" + p + "}"; }).join(" ") + ", filled with the aircraft's spelling."
      : "For a GPS or other avionics unit: the tool then follows that unit, and its actions can use the unit's placeholders.";
  }

  function currentUnit() {
    var s = $("editor").querySelector('[data-field="unit"]');
    var id = s ? s.value : "";
    var found = null;
    (meta ? meta.units : []).forEach(function (u) { if (u.id === id) found = u; });
    return found;
  }

  // "aircraft": which aircraft the tool is for. "Add this aircraft" puts in the loaded one's file (X-Plane: the .acf)
  // or folder (MSFS), which is specific enough not to catch its siblings (Cessna_172SP.acf vs Cessna_172SP_G1000.acf).
  function aircraftBox() {
    var t = el("textarea", { "data-field": "aircraft", rows: "2", spellcheck: "false", class: "mono", placeholder: "e.g. Cessna_172SP_G1000.acf" });
    t.value = (ed.original.aircraft || []).join("\n");
    t.addEventListener("input", dirty);
    var add = el("button", { type: "button", class: "quiet small", text: "Add this aircraft" });
    var note = el("span", { class: "result", role: "status" });
    add.addEventListener("click", function () {
      request("GET", "/api/status").then(function (r) {
        var path = r.ok && r.data.sim.connected ? r.data.sim.aircraft : null;
        if (!path) { note.textContent = "No aircraft loaded right now."; return; }
        var parts = String(path).split(/[\\/]/).filter(function (p) { return p; });
        var pick = parts.length ? parts[parts.length - 1] : path;
        if (/\.(cfg|flt|air)$/i.test(pick) && parts.length > 1) pick = parts[parts.length - 2];
        var lines = t.value.split(/\r?\n/).map(function (x) { return x.trim(); }).filter(function (x) { return x; });
        if (lines.indexOf(pick) < 0) lines.push(pick);
        t.value = lines.join("\n");
        note.textContent = "Added " + pick + " (" + path + ").";
        dirty();
      }).catch(function () { note.textContent = "Couldn't reach the app."; });
    });
    var box = el("div", { class: "aircraft-box" }, [t, el("div", { class: "slot-row" }, [add, note])]);
    box.id = "aircraft-box";
    return box;
  }

  function requiresBox() {
    var t = el("textarea", { "data-field": "requires", rows: "2", spellcheck: "false", class: "mono", placeholder: "e.g. AS430_GNS430_GPS_INNER" });
    t.value = (ed.original.requires || []).join("\n");
    t.addEventListener("input", dirty);
    return t;
  }

  function dirty() {
    if (!ed) return;
    ed.dirty = true;
    ed.discardArmed = false;
  }

  // --- Pages and encoder slots ------------------------------------------------------------------

  function pageTabs() {
    var bar = el("div", { class: "page-tabs", id: "page-tabs" });
    fillTabs(bar);
    return bar;
  }

  function fillTabs(bar) {
    bar = bar || $("page-tabs");
    bar.textContent = "";
    if (ed.pages.length > 1) {
      ed.pages.forEach(function (p, i) {
        var b = el("button", { type: "button", class: "tab", text: "Page " + (i + 1), "aria-pressed": i === ed.page ? "true" : "false" });
        b.addEventListener("click", function () { ed.page = i; fillTabs(); renderSlots(); });
        bar.appendChild(b);
      });
    }
    var add = el("button", { type: "button", class: "tab add", text: ed.pages.length > 1 ? "Add a page" : "Add a second page" });
    add.title = "Pages switch with page:next on a press, like the transponder's two pages of digits.";
    add.addEventListener("click", function () {
      ed.pages.push({ left: {}, right: {}, extra: {} });
      ed.page = ed.pages.length - 1;
      dirty(); fillTabs(); renderSlots();
    });
    bar.appendChild(add);
    if (ed.pages.length > 1) {
      var drop = el("button", { type: "button", class: "tab add", text: "Remove page " + (ed.page + 1) });
      drop.addEventListener("click", function () {
        ed.pages.splice(ed.page, 1);
        ed.page = Math.max(0, ed.page - 1);
        dirty(); fillTabs(); renderSlots();
      });
      bar.appendChild(drop);
    }
  }

  function renderSlots() {
    var box = $("encoder-slots");
    box.textContent = "";
    var page = ed.pages[ed.page];
    SIDES.forEach(function (side) {
      var group = el("fieldset", { class: "slot-group" }, [el("legend", { text: side.label })]);
      SLOTS.forEach(function (slot) {
        var at = { page: ed.page, side: side.key, slot: slot.key };
        var value = page[side.key][slot.key] || "";
        var id = "slot-" + side.key + "-" + slot.key;
        var inp = el("input", { type: "text", id: id, class: "mono action", value: value, spellcheck: "false", autocomplete: "off",
          placeholder: side.key === "left" && slot.key === "cw" ? "e.g. event:COM_RADIO_WHOLE_INC" : "", "data-slot": path(at) });
        inp.value = value;
        inp.addEventListener("input", function () {
          setSlot(at, inp.value);
          scheduleCheck(at);
        });
        var tryBtn = el("button", { type: "button", class: "quiet small", text: "Try" });
        tryBtn.title = "Send this action to the sim now";
        tryBtn.addEventListener("click", function () { tryAction(at); });
        var learnBtn = el("button", { type: "button", class: "quiet small", text: "Learn", "aria-pressed": same(ed.learnAt, at) ? "true" : "false" });
        learnBtn.title = "Work the control in the cockpit and pick what changed";
        learnBtn.addEventListener("click", function () { startLearning(at); });

        group.appendChild(el("div", { class: "slot" }, [
          el("label", { for: id, text: slot.label }),
          el("div", { class: "slot-row" }, [inp, tryBtn, learnBtn]),
          el("p", { class: "slot-check", id: "check-" + path(at) }),
        ]));
        if (same(ed.learnAt, at)) group.appendChild(learnPanel());
        if (value) showCheck(at);
      });
      box.appendChild(group);
    });
    recheckAll();
  }

  function path(at) { return at.page + "-" + at.side + "-" + at.slot; }
  function same(a, b) { return !!a && !!b && a.page === b.page && a.side === b.side && a.slot === b.slot; }

  function setSlot(at, value) {
    var b = ed.pages[at.page][at.side];
    if (value && value.trim()) b[at.slot] = value.trim(); else delete b[at.slot];
    dirty();
  }

  // --- Checking and trying actions --------------------------------------------------------------

  var timers = {};
  function scheduleCheck(at) {
    var p = path(at);
    clearTimeout(timers[p]);
    timers[p] = setTimeout(function () { check(at); }, 300);
  }

  function recheckAll() {
    if (!ed) return;
    ed.pages.forEach(function (page, i) {
      SIDES.forEach(function (side) {
        SLOTS.forEach(function (slot) {
          if (page[side.key][slot.key] && i === ed.page) check({ page: i, side: side.key, slot: slot.key });
        });
      });
    });
  }

  function unitId() { var u = currentUnit(); return u ? u.id : null; }

  // The tool's own {vars} (older tools have them) are filled here; the unit's are filled by the app.
  function withVars(action) {
    var vars = ed.original.vars || {};
    return action.replace(/\{(\w+)\}/g, function (m, name) { return Object.prototype.hasOwnProperty.call(vars, name) ? vars[name] : m; });
  }

  function check(at) {
    var action = ed.pages[at.page][at.side][at.slot];
    if (!action) { ed.checks[path(at)] = null; showCheck(at); return; }
    request("POST", "/api/actions/check", { action: withVars(action), unit: unitId() }).then(function (r) {
      if (!ed) return;
      ed.checks[path(at)] = r.data;
      showCheck(at);
    }).catch(function () {});
  }

  function showCheck(at, override) {
    var line = $("check-" + path(at));
    if (!line) return;
    var c = override || ed.checks[path(at)];
    if (!c) { line.textContent = ""; line.removeAttribute("data-kind"); return; }
    if (c.ok) {
      line.textContent = c.sent ? "Sent to the sim." : c.needsBridge ? "OK. Needs the WASM bridge." : "OK";
      line.setAttribute("data-kind", "ok");
    } else {
      line.textContent = c.error || "Not valid.";
      line.setAttribute("data-kind", "fault");
    }
  }

  function tryAction(at) {
    var action = ed.pages[at.page][at.side][at.slot];
    if (!action) { showCheck(at, { ok: false, error: "Nothing to try: write an action first." }); return; }
    if (/^\s*page:next\s*$/i.test(action)) { showCheck(at, { ok: false, error: "page:next only does something on the pad." }); return; }
    request("POST", "/api/actions/try", { action: withVars(action), unit: unitId() }).then(function (r) {
      if (!ed) return;
      showCheck(at, r.ok ? { ok: true, sent: true } : r.data || { ok: false, error: "Couldn't send it." });
    }).catch(function () { showCheck(at, { ok: false, error: "Couldn't reach the app." }); });
  }

  // --- Learn mode ----------------------------------------------------------------------------------

  function startLearning(at) {
    var restart = !ed.learnAt;
    ed.learnAt = same(ed.learnAt, at) ? null : at;   // the same button again closes it
    if (!ed.learnAt) {
      request("POST", "/api/learn/stop").catch(function () {});
      renderSlots();
      return;
    }
    renderSlots();
    if (restart || !ed.learn || !ed.learn.active)
      request("POST", "/api/learn/start").then(function (r) { if (r.ok) onLearn(r.data); }).catch(function () {});
  }

  function onLearn(status) {
    if (!ed || !ed.learnAt) return;
    ed.learn = status;
    var old = $("learn-panel");
    if (old) old.parentNode.replaceChild(learnPanel(), old);
  }

  function learnPanel() {
    var s = ed.learn;
    var at = ed.learnAt;
    var slotLabel = "";
    SLOTS.forEach(function (x) { if (x.key === at.slot) slotLabel = x.label.toLowerCase(); });
    var box = el("div", { class: "learn", id: "learn-panel", "aria-live": "polite" });

    var head;
    if (!s || !s.active) head = s ? "Learning stopped." : "Starting...";
    else if (s.settling) head = "Hands off for a moment: anything that moves now is ignored.";
    else head = "Now work the control in the cockpit (" + slotLabel + "). Whatever changes shows up here.";
    box.appendChild(el("p", { class: "learn-head", text: head }));
    if (s && s.active && !s.lVars && s.sim !== "xplane") box.appendChild(el("p", { class: "help", text: "Only input events are watched: L-vars need the WASM bridge." }));

    var candidates = s && s.candidates ? s.candidates.slice(0, 8) : [];
    if (s && s.active && !s.settling && !candidates.length)
      box.appendChild(el("p", { class: "help", text: s.sim === "xplane"
        ? "Nothing yet. Every command that runs and every cockpit or add-on dataref that moves shows up here; if a control still shows nothing, look for it in the Explorer."
        : "Nothing yet. Some controls are only sim events or H-events, which can't be watched; Recon's notes and the aircraft's behaviors are the way to find those." }));

    var list = el("ul", { class: "learn-list" });
    candidates.forEach(function (c) {
      var runs = c.values.filter(function (v) { return v === 1; }).length;
      var trail = c.source === "command" ? "Ran " + (runs === 1 ? "once" : runs + " times") : c.values.slice(-6).map(num).join(" → ");
      var here = c.suggestions.filter(function (x) { return x.slot === at.slot; });
      var other = c.suggestions.filter(function (x) { return x.slot !== at.slot; });
      var picks = el("div", { class: "learn-picks" });
      here.concat(other).forEach(function (x) {
        var b = el("button", { type: "button", class: x.slot === at.slot ? "pick" : "pick other", title: x.why });
        b.appendChild(el("span", { class: "pick-why", text: x.why }));
        b.appendChild(el("code", { text: x.action }));
        b.addEventListener("click", function () { usePick(c, x); });
        picks.appendChild(b);
      });
      var mute = el("button", { type: "button", class: "quiet small", text: "Not this one" });
      mute.addEventListener("click", function () {
        request("POST", "/api/learn/mute", { source: c.source, name: c.name }).then(function (r) { if (r.ok) onLearn(r.data); });
      });
      list.appendChild(el("li", null, [
        el("div", { class: "learn-var" }, [
          el("code", { class: "learn-name", text: c.name }),
          el("span", { class: "tag", text: { lVar: "L-var", command: "Command", dataref: "Dataref" }[c.source] || "Input event" }),
          mute,
        ]),
        el("p", { class: "learn-trail", text: trail + (c.changes > 1 && c.source !== "command" ? "   (" + c.changes + " changes)" : "") }),
        picks,
      ]));
    });
    box.appendChild(list);

    var stop = el("button", { type: "button", class: "quiet small", text: "Stop learning" });
    stop.addEventListener("click", function () { startLearning(at); });
    box.appendChild(stop);
    return box;
  }

  // Use a suggestion for its slot; the matching other direction (or the release) is filled too, if it's empty.
  function usePick(c, pick) {
    var at = ed.learnAt;
    var target = { page: at.page, side: at.side, slot: pick.slot };
    setSlot(target, pick.action);
    var partner = PAIR[pick.slot];
    if (partner && !ed.pages[at.page][at.side][partner]) {
      c.suggestions.forEach(function (x) {
        if (x.slot === partner && !ed.pages[at.page][at.side][partner]) setSlot({ page: at.page, side: at.side, slot: partner }, x.action);
      });
    }
    renderSlots();
    status("Filled in from " + c.name + ". Try it, then save.");
  }

  function num(v) {
    var r = Math.round(v * 1e6) / 1e6;
    return String(r);
  }

  // --- Saving ------------------------------------------------------------------------------------

  function readForm() {
    var root = $("editor");
    function val(key) { var e = root.querySelector('[data-field="' + key + '"]'); return e ? e.value.trim() : ""; }
    var tool = copy(ed.original);
    tool.id = val("id");
    tool.label = val("label");
    ["display", "speak", "readout", "unit"].forEach(function (k) { var v = val(k); if (v) tool[k] = v; else delete tool[k]; });
    if (tool.unit) delete tool.keys;
    if (val("layer") === "fd") tool.layer = "fd"; else delete tool.layer;
    var requires = val("requires").split(/\r?\n/).map(function (x) { return x.trim(); }).filter(function (x) { return x; });
    if (requires.length) tool.requires = requires; else delete tool.requires;
    var aircraft = val("aircraft").split(/\r?\n/).map(function (x) { return x.trim(); }).filter(function (x) { return x; });
    if (aircraft.length) tool.aircraft = aircraft; else delete tool.aircraft;

    function binding(b) {
      var out = {};
      SLOTS.forEach(function (s) { if (b[s.key]) out[s.key] = b[s.key]; });
      Object.keys(b).forEach(function (k) { if (!(k in out) && SLOTS.every(function (s) { return s.key !== k; })) out[k] = b[k]; });
      return Object.keys(out).length ? out : null;
    }
    delete tool.left; delete tool.right; delete tool.pages;
    if (ed.pages.length === 1) {
      var l = binding(ed.pages[0].left), r = binding(ed.pages[0].right);
      if (l) tool.left = l;
      if (r) tool.right = r;
    } else {
      tool.pages = ed.pages.map(function (p) {
        var o = Object.assign({}, p.extra);
        var l = binding(p.left), r = binding(p.right);
        if (l) o.left = l;
        if (r) o.right = r;
        return o;
      });
    }
    return tool;
  }

  function saveTool() {
    var tool = readForm();
    if (!tool.label) { status("Give the tool a name.", true); return; }
    if (!tool.id) { status("Give the tool an id, e.g. " + slug(tool.label) + ".", true); return; }
    var headers = ed.etag ? { "If-Match": ed.etag } : {};
    status("Saving...");
    request("PUT", "/api/tools/" + encodeURIComponent(tool.id), { tool: tool, create: ed.create }, headers).then(function (r) {
      if (!ed) return;
      if (r.ok) {
        ed.etag = r.data.etag;
        ed.original = tool;
        ed.dirty = false;
        if (ed.create) { ed.create = false; ed.source = "yours"; render(); }
        else if (ed.source === "shipped") { ed.source = "changed"; render(); }
        status(r.data.warnings && r.data.warnings.length ? "Saved. " + r.data.warnings.join(" ") : "Saved. It applies on the pad now.");
        return;
      }
      if (r.status === 412) { status("tools.json changed since you opened this tool. Go back and open it again to see the current version.", true); return; }
      status(r.data && r.data.error ? r.data.error : "Couldn't save.", true);
    }).catch(function () { status("Couldn't reach the app. Nothing was saved.", true); });
  }

  function removeTool(done) {
    var headers = ed.etag ? { "If-Match": ed.etag } : {};
    request("DELETE", "/api/tools/" + encodeURIComponent(ed.original.id), undefined, headers).then(function (r) {
      if (r.ok) { close(); var s = $("save-state"); s.textContent = done; s.setAttribute("data-kind", "info"); return; }
      status(r.status === 412 ? "tools.json changed since you opened this tool. Go back and open it again." : (r.data && r.data.error) || "Couldn't remove it.", true);
    }).catch(function () { status("Couldn't reach the app.", true); });
  }

  function slug(s) { return (s || "my-tool").toLowerCase().replace(/[^a-z0-9]+/g, "-").replace(/^-|-$/g, "") || "my-tool"; }

  function status(text, fault) {
    var s = $("editor-state");
    if (!s) return;
    s.textContent = text;
    s.setAttribute("data-kind", fault ? "fault" : "info");
  }

  function syntaxHelp() {
    var d = el("details", { class: "syntax" }, [el("summary", { text: "Action forms" })]);
    var rows = (meta ? meta.syntax : []).map(function (x) {
      return el("tr", null, [
        el("td", null, [el("code", { text: x.form })]),
        el("td", { text: x.meaning + (x.bridge ? " Needs the WASM bridge." : "") }),
      ]);
    });
    d.appendChild(el("table", null, [el("tbody", null, rows)]));
    return d;
  }

  window.CLIKSTP_EDITOR = { open: open, onLearn: onLearn };
})();
