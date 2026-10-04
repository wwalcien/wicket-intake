(function () {
  var reduce = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
  var board = document.getElementById("board");
  var briefing = document.getElementById("briefing");
  var text = document.getElementById("briefing-text");
  var orb = document.getElementById("briefing-orb");
  if (!board || !briefing) return;

  function dialogs() {
    return Array.prototype.slice.call(document.querySelectorAll("dialog.sheet"));
  }

  function closeAll() {
    dialogs().forEach(function (dialog) {
      if (dialog.open) dialog.close();
    });
  }

  function showBoard(on) {
    board.hidden = !on;
    briefing.hidden = on;
  }

  function openSheet(id) {
    var dialog = document.getElementById("sheet-" + id);
    if (!dialog) return;
    closeAll();
    if (dialog.open) return;
    var card = document.querySelector('[data-open="' + id + '"]');
    dialog.showModal();
    if (reduce || !card || !dialog.animate) return;
    var from = card.getBoundingClientRect();
    var to = dialog.getBoundingClientRect();
    if (!to.width || !to.height) return;
    var dx = from.left + from.width / 2 - (to.left + to.width / 2);
    var dy = from.top + from.height / 2 - (to.top + to.height / 2);
    var sx = Math.max(0.2, from.width / to.width);
    var sy = Math.max(0.2, from.height / to.height);
    dialog.animate(
      [
        { transform: "translate(" + dx + "px, " + dy + "px) scale(" + sx + ", " + sy + ")", opacity: 0.7 },
        { transform: "none", opacity: 1 }
      ],
      { duration: 280, easing: "cubic-bezier(.2,.8,.2,1)" }
    );
  }

  function sync() {
    var id = (location.hash || "").replace("#", "");
    if (!id || id === "briefing") {
      showBoard(false);
      closeAll();
      return;
    }
    showBoard(true);
    if (id === "file") {
      closeAll();
      return;
    }
    openSheet(id);
  }

  document.querySelectorAll("[data-open]").forEach(function (button) {
    button.addEventListener("click", function () {
      location.hash = button.getAttribute("data-open");
    });
  });

  dialogs().forEach(function (dialog) {
    dialog.addEventListener("close", function () {
      var id = dialog.id.replace("sheet-", "");
      if ((location.hash || "").replace("#", "") === id) location.hash = "file";
    });
    dialog.querySelectorAll("[data-close]").forEach(function (button) {
      button.addEventListener("click", function () {
        dialog.close();
      });
    });
  });

  window.addEventListener("hashchange", sync);

  if (text && !reduce) {
    var paras = Array.prototype.slice.call(text.querySelectorAll("p"));
    var fulls = paras.map(function (paragraph) { return paragraph.textContent || ""; });
    paras.forEach(function (paragraph) { paragraph.textContent = ""; });
    briefing.classList.add("is-typing");
    if (orb) orb.classList.add("is-thinking");
    window.setTimeout(function () {
      if (orb) orb.classList.remove("is-thinking");
      var paragraphIndex = 0;
      var index = 0;
      var step = function () {
        if (paragraphIndex >= paras.length) {
          briefing.classList.remove("is-typing");
          return;
        }
        index += 3;
        paras[paragraphIndex].textContent = fulls[paragraphIndex].slice(0, index);
        if (index < fulls[paragraphIndex].length) {
          window.setTimeout(step, 16);
          return;
        }
        paragraphIndex += 1;
        index = 0;
        window.setTimeout(step, 90);
      };
      step();
    }, 700);
  }

  sync();
})();
