// Tabs, copy buttons and a small SQL highlighter. No dependencies.
(function () {
  "use strict";

  // --- Tabs (WAI-ARIA tabs pattern) ---
  var tabs = Array.prototype.slice.call(document.querySelectorAll('[role="tab"]'));
  function select(tab) {
    tabs.forEach(function (t) {
      var on = t === tab;
      t.setAttribute("aria-selected", on ? "true" : "false");
      t.tabIndex = on ? 0 : -1;
      document.getElementById(t.getAttribute("aria-controls")).hidden = !on;
    });
  }
  tabs.forEach(function (tab, i) {
    tab.addEventListener("click", function () { select(tab); });
    tab.addEventListener("keydown", function (e) {
      var next = null;
      if (e.key === "ArrowRight") next = tabs[(i + 1) % tabs.length];
      else if (e.key === "ArrowLeft") next = tabs[(i - 1 + tabs.length) % tabs.length];
      else if (e.key === "Home") next = tabs[0];
      else if (e.key === "End") next = tabs[tabs.length - 1];
      if (next) { e.preventDefault(); select(next); next.focus(); }
    });
  });

  // --- Copy buttons ---
  document.querySelectorAll("[data-copy]").forEach(function (btn) {
    btn.addEventListener("click", function () {
      var text = btn.getAttribute("data-copy");
      var done = function () {
        btn.textContent = "Copied";
        setTimeout(function () { btn.textContent = "Copy"; }, 1500);
      };
      if (navigator.clipboard) navigator.clipboard.writeText(text).then(done, function () {});
    });
  });

  // --- SQL highlighting ---
  var keywords = (
    "add alter and as asc begin by call cascade case cast catch check close constraint create cross " +
    "current_timestamp cursor deallocate declare default delete desc diagnostics distinct else end " +
    "errcode exception exec execute exists fetch first for foreign from function generated get if " +
    "identity in increment inout insert into is join key language last lateral left like limit loop " +
    "merge message nocount not null nulls of on or order outer output perform primary print procedure " +
    "raise references return returning returns select set stacked start table then throw to top try " +
    "union update using values when where while with by always notice others use_column variable_conflict"
  ).split(" ");
  var kw = {};
  keywords.forEach(function (k) { kw[k] = true; });

  function esc(s) {
    return s.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");
  }

  var token = /(--[^\n]*)|('(?:[^']|'')*')|(\$\$)|(\b\d+(?:\.\d+)?\b)|([#@]?[A-Za-z_][A-Za-z0-9_]*)|([\s\S])/g;

  document.querySelectorAll("code.sql").forEach(function (el) {
    var src = el.textContent;
    var out = "";
    var m;
    token.lastIndex = 0;
    while ((m = token.exec(src)) !== null) {
      if (m[1]) out += '<span class="tok-com">' + esc(m[1]) + "</span>";
      else if (m[2]) out += '<span class="tok-str">' + esc(m[2]) + "</span>";
      else if (m[3]) out += '<span class="tok-kw">$$</span>';
      else if (m[4]) out += '<span class="tok-num">' + m[4] + "</span>";
      else if (m[5]) {
        var w = m[5].replace(/^#/, "");
        out += kw[w.toLowerCase()] ? '<span class="tok-kw">' + esc(m[5]) + "</span>" : esc(m[5]);
      }
      else out += esc(m[6]);
    }
    el.innerHTML = out;
  });
})();
