(function () {
  var root = document.querySelector("[data-history][data-editable='true']");
  if (!root) return;
  var store = root.querySelector("[data-store]");
  var list = root.querySelector("[data-list]");
  var editor = root.querySelector("[data-editor]");
  var addRow = root.querySelector("[data-add-row]");
  var error = root.querySelector("[data-editor-error]");
  var state = JSON.parse(store.value);
  if (!state.entries) state.entries = [];
  var editing = null;
  var months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];
  var labels = { work: "Work", study: "Study", unemployed: "Unemployed", homemaker: "Homemaker/caregiving", travel: "Travel", retired: "Retired", other: "Other" };

  function pad(value) { return value < 10 ? "0" + value : String(value); }
  function parseMonth(text) {
    if (!text || text.indexOf("-") < 0) return null;
    var parts = text.split("-");
    var year = Number(parts[0]);
    var month = Number(parts[1]);
    if (!year || month < 1 || month > 12) return null;
    return year * 12 + (month - 1);
  }
  function labelOf(index) {
    var year = Math.floor(index / 12);
    return months[index % 12] + " " + year;
  }
  function asOfIndex() {
    var text = root.getAttribute("data-asof") || "";
    return parseMonth(text.slice(0, 7));
  }
  function rangeOf(entry) {
    var start = parseMonth(entry.from);
    if (start === null) return null;
    var end = entry.to === "present" ? asOfIndex() : parseMonth(entry.to);
    if (end === null || end < start) return null;
    return { start: start, end: end };
  }
  function paintCoverage() {
    var bar = root.querySelector("[data-coverage]");
    var messages = root.querySelector("[data-messages]");
    var lookback = Number(root.getAttribute("data-lookback") || "0");
    var end = asOfIndex();
    if (!bar || !messages || !lookback || end === null) return;
    var start = end - lookback * 12;
    var ranges = state.entries.map(rangeOf).filter(Boolean);
    var kinds = [];
    var uncovered = [];
    for (var month = start; month <= end; month++) {
      var hits = 0;
      ranges.forEach(function (range) { if (month >= range.start && month <= range.end) hits++; });
      var kind = hits >= 2 ? "overlap" : hits === 1 ? "covered" : "open";
      if (hits === 0) uncovered.push(month);
      kinds.push({ month: month, kind: kind });
    }
    var gaps = [];
    var i = 0;
    while (i < uncovered.length) {
      var run = i;
      while (i + 1 < uncovered.length && uncovered[i + 1] === uncovered[i] + 1) i++;
      if (i - run + 1 > 1) {
        gaps.push("Missing " + labelOf(uncovered[run]) + " to " + labelOf(uncovered[i]));
        for (var mark = run; mark <= i; mark++) {
          kinds.forEach(function (item) { if (item.month === uncovered[mark]) item.kind = "gap"; });
        }
      }
      i++;
    }
    var overlaps = [];
    for (var left = 0; left < ranges.length; left++) {
      for (var right = left + 1; right < ranges.length; right++) {
        var from = Math.max(ranges[left].start, ranges[right].start);
        var to = Math.min(ranges[left].end, ranges[right].end);
        if (from <= to) overlaps.push(from === to ? "Overlap " + labelOf(from) : "Overlap " + labelOf(from) + " to " + labelOf(to));
      }
    }
    bar.textContent = "";
    kinds.forEach(function (item) {
      var tick = document.createElement("i");
      tick.className = "is-" + item.kind;
      tick.title = labelOf(item.month);
      bar.appendChild(tick);
    });
    messages.textContent = "";
    gaps.forEach(function (text) {
      var p = document.createElement("p");
      p.className = "banner";
      p.textContent = text;
      messages.appendChild(p);
    });
    overlaps.filter(function (text, index, all) { return all.indexOf(text) === index; }).sort().forEach(function (text) {
      var p = document.createElement("p");
      p.className = "meta";
      p.textContent = text;
      messages.appendChild(p);
    });
  }
  function when(entry) {
    var range = rangeOf(entry);
    if (!range) return "";
    var to = entry.to === "present" ? "Present" : labelOf(range.end);
    return labelOf(range.start) + " to " + to;
  }
  function renderList() {
    state.entries.sort(function (left, right) { return (parseMonth(right.from) || 0) - (parseMonth(left.from) || 0); });
    store.value = JSON.stringify(state);
    list.textContent = "";
    if (state.entries.length === 0) {
      var empty = document.createElement("p");
      empty.className = "meta";
      empty.textContent = "No entries yet.";
      list.appendChild(empty);
    }
    var cards = document.createElement("ol");
    cards.className = "history-cards";
    state.entries.forEach(function (entry) {
      var item = document.createElement("li");
      item.className = "history-card";
      var title = document.createElement("p");
      title.className = "history-title";
      title.textContent = labels[entry.type] || entry.type;
      var dates = document.createElement("p");
      dates.textContent = when(entry);
      var where = document.createElement("p");
      where.className = "meta";
      where.textContent = [entry.city, entry.country].filter(Boolean).join(", ");
      var row = document.createElement("p");
      row.className = "row";
      var edit = document.createElement("button");
      edit.type = "button";
      edit.className = "secondary";
      edit.textContent = "Edit";
      edit.addEventListener("click", function () { openEditor(entry.id); });
      var remove = document.createElement("button");
      remove.type = "button";
      remove.className = "secondary";
      remove.textContent = "Remove";
      remove.addEventListener("click", function () {
        state.entries = state.entries.filter(function (item) { return item.id !== entry.id; });
        renderList();
        paintCoverage();
      });
      row.appendChild(edit);
      row.appendChild(remove);
      item.appendChild(title);
      item.appendChild(dates);
      item.appendChild(where);
      item.appendChild(row);
      cards.appendChild(item);
    });
    list.appendChild(cards);
  }
  function field(name) { return editor.querySelector("[data-field='" + name + "']"); }
  function showType(type) {
    editor.querySelectorAll("[data-for]").forEach(function (block) {
      var mode = block.getAttribute("data-for");
      var on = mode === type || (mode === "note" && (type === "unemployed" || type === "other"));
      block.hidden = !on;
    });
  }
  function openEditor(id) {
    editing = id;
    var entry = state.entries.filter(function (item) { return item.id === id; })[0] || { type: "work" };
    ["type", "from", "city", "country", "employer", "jobTitle", "noc", "teer", "paid", "institution", "program", "credential", "studyLoad", "note"].forEach(function (name) {
      field(name).value = entry[name] || (name === "type" ? "work" : "");
    });
    field("hoursPerWeek").value = entry.hoursPerWeek || "";
    field("present").checked = entry.to === "present";
    field("to").value = entry.to && entry.to !== "present" ? entry.to : "";
    field("to").disabled = field("present").checked;
    error.textContent = "";
    editor.querySelector("[data-editor-title]").textContent = id ? "Edit this entry" : "Add an entry";
    list.hidden = true;
    addRow.hidden = true;
    editor.hidden = false;
    showType(field("type").value);
  }
  function closeEditor() {
    editing = null;
    editor.hidden = true;
    list.hidden = false;
    addRow.hidden = false;
  }
  function valueOf(entry) {
    var type = field("type").value;
    entry.type = type;
    entry.from = field("from").value;
    entry.to = field("present").checked ? "present" : field("to").value;
    entry.city = field("city").value.trim();
    entry.country = field("country").value.trim();
    entry.employer = type === "work" ? field("employer").value.trim() : null;
    entry.jobTitle = type === "work" ? field("jobTitle").value.trim() : null;
    entry.noc = type === "work" ? field("noc").value.trim() : null;
    entry.teer = type === "work" ? field("teer").value : null;
    entry.hoursPerWeek = type === "work" && field("hoursPerWeek").value ? Number(field("hoursPerWeek").value) : null;
    entry.paid = type === "work" ? field("paid").value : null;
    entry.institution = type === "study" ? field("institution").value.trim() : null;
    entry.program = type === "study" ? field("program").value.trim() : null;
    entry.credential = type === "study" ? field("credential").value : null;
    entry.studyLoad = type === "study" ? field("studyLoad").value : null;
    entry.note = type === "unemployed" || type === "other" ? field("note").value.trim() : null;
    return entry;
  }
  function problem(entry) {
    if (!entry.from || !entry.to) return "Enter the months this entry covers.";
    if (rangeOf(entry) === null) return "The end month is before the start month.";
    if (!entry.city || !entry.country) return "Enter the city and country.";
    if (entry.type === "work" && (!entry.employer || !entry.jobTitle || !entry.hoursPerWeek || !entry.paid)) return "Work needs an employer, a job title, hours per week, and paid or unpaid.";
    if (entry.type === "study" && (!entry.institution || !entry.program || !entry.credential || !entry.studyLoad)) return "Study needs an institution, a program, a credential, and full or part time.";
    if ((entry.type === "unemployed" || entry.type === "other") && !entry.note) return "Add a short note.";
    return "";
  }
  function commit() {
    var entry = valueOf({ id: editing || ("h" + Date.now()) });
    var message = problem(entry);
    error.textContent = message;
    if (message) return false;
    state.entries = state.entries.filter(function (item) { return item.id !== entry.id; });
    state.entries.push(entry);
    closeEditor();
    renderList();
    paintCoverage();
    return true;
  }
  root.querySelector("[data-add]").addEventListener("click", function () { openEditor(null); });
  root.querySelector("[data-cancel]").addEventListener("click", closeEditor);
  root.querySelector("[data-commit]").addEventListener("click", commit);
  field("type").addEventListener("change", function () { showType(field("type").value); });
  field("present").addEventListener("change", function () {
    field("to").disabled = field("present").checked;
    if (field("present").checked) field("to").value = "";
  });
  var form = root.closest("form");
  if (form) form.addEventListener("submit", function (event) {
    if (!editor.hidden && !commit()) event.preventDefault();
  });
  renderList();
  paintCoverage();
})();
