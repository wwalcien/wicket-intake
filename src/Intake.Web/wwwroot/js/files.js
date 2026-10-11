(function () {
  var tiles = document.querySelectorAll("[data-file-tile]");
  if (!tiles.length) return;

  function meterKey(key) {
    return document.querySelector('.doc-meter i[data-key="' + key + '"]');
  }

  function paint(tile, payload, previous) {
    var chip = tile.querySelector(".file-chip");
    if (!chip) return;
    if (tile.getAttribute("data-versions") === "1" && previous && previous.name) {
      var list = tile.querySelector(".version-list");
      if (!list) {
        list = document.createElement("ul");
        list.className = "version-list";
        chip.insertAdjacentElement("afterend", list);
      }
      var item = document.createElement("li");
      var name = document.createElement("span");
      name.className = "chip-name";
      name.textContent = previous.name;
      var meta = document.createElement("span");
      meta.className = "meta";
      meta.textContent = previous.meta ? "Earlier. " + previous.meta : "Earlier.";
      item.appendChild(name);
      item.appendChild(meta);
      if (previous.href) {
        var link = document.createElement("a");
        link.href = previous.href;
        link.target = "_blank";
        link.rel = "noopener noreferrer";
        link.className = "chip-view";
        link.appendChild(document.createTextNode("View"));
        var icon = document.createElementNS("http://www.w3.org/2000/svg", "svg");
        icon.setAttribute("class", "external-icon");
        icon.setAttribute("viewBox", "0 0 24 24");
        icon.setAttribute("width", "12");
        icon.setAttribute("height", "12");
        icon.setAttribute("aria-hidden", "true");
        var shape = document.createElementNS("http://www.w3.org/2000/svg", "path");
        shape.setAttribute("fill", "currentColor");
        shape.setAttribute("d", "M14 3h7v7h-2V6.4l-9.3 9.3-1.4-1.4L17.6 5H14V3zM5 5h6v2H7v10h10v-4h2v6H5V5z");
        icon.appendChild(shape);
        link.appendChild(icon);
        var hint = document.createElement("span");
        hint.className = "sr-only";
        hint.textContent = " opens in a new tab";
        link.appendChild(hint);
        item.appendChild(link);
      }
      list.insertBefore(item, list.firstChild);
    }

    chip.classList.remove("is-empty");
    var nameNode = chip.querySelector(".chip-name");
    var metaNode = chip.querySelector(".chip-meta");
    if (nameNode) nameNode.textContent = payload.name || "";
    if (metaNode) {
      var bits = [];
      if (payload.sizeLabel) bits.push(payload.sizeLabel);
      if (payload.uploadedAt) bits.push(payload.uploadedAt);
      metaNode.textContent = bits.join(" · ");
    }
    var view = chip.querySelector(".chip-view");
    if (view && payload.documentId) {
      var url = new URL(view.getAttribute("href"), window.location.origin);
      url.searchParams.set("docId", payload.documentId);
      if (payload.versionId) url.searchParams.set("copy", payload.versionId);
      else url.searchParams.delete("copy");
      view.setAttribute("href", url.pathname + url.search);
      view.classList.remove("is-empty");
    }

    var pick = tile.querySelector("[data-pick]");
    if (pick) pick.textContent = "Replace";
    if (tile.classList.contains("tone-missing")) {
      tile.classList.remove("tone-missing");
      if (!tile.classList.contains("tone-change")) tile.classList.add("tone-uploaded");
      var segment = meterKey(tile.getAttribute("data-key"));
      if (segment && !segment.classList.contains("on-ok") && !segment.classList.contains("on-warn")) {
        segment.classList.add("on-ok");
        var count = document.querySelector(".doc-count");
        if (count) {
          var next = Number(count.getAttribute("data-uploaded") || "0") + 1;
          var total = count.getAttribute("data-total") || "0";
          count.setAttribute("data-uploaded", String(next));
          count.textContent = next + " of " + total + " uploaded.";
        }
      }
    }
  }

  function send(form, file) {
    var tile = form.closest("[data-file-tile]");
    var status = form.querySelector(".file-status");
    var progress = form.querySelector(".file-progress");
    var bar = progress ? progress.querySelector("span") : null;
    var pick = form.querySelector("[data-pick]");
    var chip = tile.querySelector(".file-chip");
    var previous = null;
    if (chip && !chip.classList.contains("is-empty")) {
      var view = chip.querySelector(".chip-view");
      previous = {
        name: (chip.querySelector(".chip-name") || {}).textContent || "",
        meta: (chip.querySelector(".chip-meta") || {}).textContent || "",
        href: view && !view.classList.contains("is-empty") ? view.getAttribute("href") : ""
      };
    }
    if (status) {
      status.textContent = "";
      status.className = "file-status";
    }
    if (progress) progress.hidden = false;
    if (bar) bar.style.width = "8%";
    if (pick) {
      pick.disabled = true;
      pick.textContent = "Uploading";
    }
    var data = new FormData(form);
    data.set("file", file, file.name);
    var xhr = new XMLHttpRequest();
    xhr.open("POST", form.getAttribute("action"));
    xhr.timeout = 150000;
    xhr.setRequestHeader("X-Wicket-Upload", "1");
    xhr.setRequestHeader("Accept", "application/json");
    xhr.upload.onload = function () {
      var fill = form.querySelector("[name=fill]");
      if (status) status.textContent = fill && fill.checked ? "Reading the scan into your answers." : "Saving the file.";
      if (pick) pick.textContent = "Reading";
    };
    xhr.upload.onprogress = function (event) {
      if (!bar || !event.lengthComputable || !event.total) return;
      var percent = Math.max(8, Math.round((event.loaded / event.total) * 100));
      bar.style.width = percent + "%";
    };
    xhr.onload = function () {
      if (pick) pick.disabled = false;
      if (bar) bar.style.width = "100%";
      var payload = null;
      try { payload = JSON.parse(xhr.responseText); } catch (error) { payload = null; }
      if (xhr.status >= 200 && xhr.status < 300 && payload && payload.ok) {
        paint(tile, payload, previous);
        if (payload.review) {
          var path = window.location.pathname;
          if (path.indexOf("/mine/") >= 0) {
            var params = new URLSearchParams(window.location.search);
            params.set("section", "documents");
            params.delete("step");
            window.location.assign(path + "?" + params.toString());
          } else {
            var target = path + window.location.search + "#documents";
            if (window.location.pathname + window.location.search + window.location.hash === target)
              window.location.reload();
            else
              window.location.assign(target);
          }
          return;
        }
        if (progress) progress.hidden = true;
        if (status) {
          status.textContent = "Saved.";
          status.className = "file-status is-ok";
        }
        return;
      }
      if (progress) progress.hidden = true;
      if (pick) pick.textContent = previous && previous.name ? "Replace" : "Upload";
      if (status) {
        status.textContent = payload && payload.error ? payload.error : "Upload failed.";
        status.className = "file-status is-bad";
      }
    };
    xhr.onerror = function () {
      if (pick) {
        pick.disabled = false;
        pick.textContent = previous && previous.name ? "Replace" : "Upload";
      }
      if (progress) progress.hidden = true;
      if (status) {
        status.textContent = "Upload failed.";
        status.className = "file-status is-bad";
      }
    };
    xhr.ontimeout = function () {
      if (pick) {
        pick.disabled = false;
        pick.textContent = previous && previous.name ? "Replace" : "Upload";
      }
      if (progress) progress.hidden = true;
      if (status) {
        status.textContent = "The scan took too long to read. Try again.";
        status.className = "file-status is-bad";
      }
    };
    xhr.send(data);
  }

  tiles.forEach(function (tile) {
    var form = tile.querySelector("[data-file-form]");
    if (!form) return;
    var input = form.querySelector("input[type=file]");
    var pick = form.querySelector("[data-pick]");
    if (pick && input) {
      pick.addEventListener("click", function () { input.click(); });
      input.addEventListener("change", function () {
        if (input.files && input.files[0]) {
          send(form, input.files[0]);
          input.value = "";
        }
      });
    }
    ["dragenter", "dragover"].forEach(function (name) {
      tile.addEventListener(name, function (event) {
        event.preventDefault();
        tile.classList.add("is-over");
      });
    });
    tile.addEventListener("dragleave", function (event) {
      if (event.target === tile) tile.classList.remove("is-over");
    });
    tile.addEventListener("drop", function (event) {
      event.preventDefault();
      tile.classList.remove("is-over");
      var file = event.dataTransfer && event.dataTransfer.files && event.dataTransfer.files[0];
      if (file) send(form, file);
    });
  });
})();
