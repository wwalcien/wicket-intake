(function () {
  var dialog = document.querySelector("dialog.sheet");
  if (!dialog) return;
  var leaving = false;
  dialog.querySelectorAll("form").forEach(function (form) {
    form.addEventListener("submit", function () { leaving = true; });
  });
  if (!dialog.open) dialog.showModal();
  dialog.addEventListener("close", function () {
    if (leaving) return;
    if (location.search.indexOf("section=") >= 0) location.href = location.pathname;
  });
  dialog.querySelectorAll("[data-close]").forEach(function (button) {
    button.addEventListener("click", function () {
      dialog.close();
    });
  });
})();
