// The application's keyboard shortcuts, for the platforms where the page itself has to catch them
// (Windows: WebView2 has no menu bar to own the keys). Letters are matched by physical key (code),
// so Ctrl+E is the same key on a Russian or German layout.
let listener = null;

function commandFor(e) {
  if (!e.ctrlKey || e.metaKey || e.altKey) return null;
  if (e.key === "Enter" && !e.shiftKey) return "ToggleSearch";
  if (e.code === "KeyE" && !e.shiftKey) return "ExportResults";
  if (e.code === "Comma" || e.key === ",") return "OpenSettings";
  return null;
}

export function listen(dotnet) {
  stop();
  listener = (e) => {
    const command = commandFor(e);
    if (command === null) return;
    // Also keeps WebView2 from acting on the keys itself.
    e.preventDefault();
    e.stopPropagation();
    if (e.repeat) return;
    dotnet.invokeMethodAsync("Run", command).catch(() => {});
  };
  window.addEventListener("keydown", listener, true);
}

export function stop() {
  if (listener !== null) {
    window.removeEventListener("keydown", listener, true);
    listener = null;
  }
}
