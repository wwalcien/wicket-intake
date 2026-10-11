(function () {
  var form = document.getElementById("invite-form");
  if (!form) return;
  var preview = document.getElementById("preview");
  var submit = document.getElementById("create-link");
  var ack = document.getElementById("ack-row");
  function selected() {
    return Array.prototype.map.call(form.querySelectorAll('input[name="codes"]:checked'), function (el) { return el.value; });
  }
  function exclusive(changed) {
    if (!changed.checked) return;
    var boxes = form.querySelectorAll('input[name="codes"]');
    if (changed.value === "exploratory_pr") {
      boxes.forEach(function (el) { if (el !== changed) el.checked = false; });
    } else {
      boxes.forEach(function (el) { if (el.value === "exploratory_pr") el.checked = false; });
    }
  }
  function note(severity, message, source) {
    var p = document.createElement("p");
    p.className = severity === "block" ? "errors" : severity === "warn" ? "banner" : "meta";
    p.textContent = message + " ";
    var a = document.createElement("a");
    a.href = source;
    a.target = "_blank";
    a.rel = "noopener noreferrer";
    a.textContent = "IRCC page";
    var hint = document.createElement("span");
    hint.className = "sr-only";
    hint.textContent = " opens in a new tab";
    a.appendChild(hint);
    p.appendChild(a);
    return p;
  }
  async function refresh() {
    var codes = selected();
    var params = new URLSearchParams();
    codes.forEach(function (code) { params.append("codes", code); });
    params.set("familyForm", document.getElementById("familyForm").value);
    var response = await fetch("?handler=Preview&" + params.toString(), { headers: { "Accept": "application/json" } });
    if (!response.ok) return;
    var data = await response.json();
    preview.replaceChildren();
    if (codes.length === 0) {
      submit.disabled = true;
      ack.hidden = true;
      return;
    }
    var summary = document.createElement("p");
    summary.textContent = data.questions + " questions, " + data.shared + " shared, " + data.documents + " documents.";
    preview.appendChild(summary);
    var chips = document.createElement("p");
    chips.className = "app-chips";
    data.chips.forEach(function (chip) {
      var span = document.createElement("span");
      span.className = "app-chip";
      span.textContent = chip.label + " " + chip.count + " only on this application";
      chips.appendChild(span);
    });
    preview.appendChild(chips);
    var warned = false;
    data.hits.forEach(function (hit) {
      if (hit.severity === "warn") warned = true;
      preview.appendChild(note(hit.severity, hit.message, hit.sourceUrl));
    });
    ack.hidden = !warned;
    submit.disabled = data.blocked;
  }
  form.addEventListener("change", function (event) {
    if (event.target && event.target.name === "codes") exclusive(event.target);
    refresh();
  });
  refresh();
})();
