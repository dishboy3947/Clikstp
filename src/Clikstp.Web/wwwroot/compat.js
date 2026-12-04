// Small fallbacks for embedded browsers (MSFS's in-game panels run an older engine). Loaded before the page scripts.
// Only what these pages use is covered; a modern browser skips all of it.
(function () {
  "use strict";

  // fetch(): the subset these pages call (method, headers, body; then ok, status, text(), headers.get()).
  if (typeof window.fetch !== "function") {
    window.fetch = function (url, init) {
      init = init || {};
      return new Promise(function (resolve, reject) {
        var xhr = new XMLHttpRequest();
        xhr.open(init.method || "GET", url, true);
        var headers = init.headers || {};
        Object.keys(headers).forEach(function (k) { xhr.setRequestHeader(k, headers[k]); });
        xhr.onload = function () {
          var text = xhr.responseText;
          resolve({
            ok: xhr.status >= 200 && xhr.status < 300,
            status: xhr.status,
            text: function () { return Promise.resolve(text); },
            json: function () { return Promise.resolve(JSON.parse(text)); },
            headers: { get: function (name) { return xhr.getResponseHeader(name); } },
          });
        };
        xhr.onerror = function () { reject(new TypeError("Network request failed")); };
        xhr.ontimeout = xhr.onerror;
        xhr.send(init.body === undefined ? null : init.body);
      });
    };
  }

  // Element.closest(), used to tell whether someone is typing in an open row.
  if (window.Element && !Element.prototype.closest) {
    Element.prototype.closest = function (selector) {
      var el = this;
      var matches = el.matches || el.webkitMatchesSelector || el.msMatchesSelector;
      while (el && el.nodeType === 1) {
        if (matches.call(el, selector)) return el;
        el = el.parentElement;
      }
      return null;
    };
  }

  // Object.assign(), used by the tool editor.
  if (typeof Object.assign !== "function") {
    Object.assign = function (target) {
      for (var i = 1; i < arguments.length; i++) {
        var src = arguments[i];
        if (src) Object.keys(src).forEach(function (k) { target[k] = src[k]; });
      }
      return target;
    };
  }
})();
