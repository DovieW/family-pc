const standalone = matchMedia('(display-mode: standalone)');
export const installed = () => standalone.matches || navigator.standalone === true;

// A new service worker can take control in every window. Each window decides
// independently when it can reload without interrupting its own work.
export function startShell(canReload, onModeChange) {
  const syncDisplay = () => {
    document.documentElement.classList.toggle('standalone', installed());
    onModeChange();
  };
  standalone.addEventListener('change', syncDisplay);
  window.addEventListener('appinstalled', syncDisplay);
  syncDisplay();
  if (!window.isSecureContext || !('serviceWorker' in navigator)) return;

  let interacted = Date.now();
  let controlled = Boolean(navigator.serviceWorker.controller);
  let pending = false;
  let reloading = false;
  let registration;
  let lastCheck = 0;
  const banner = document.querySelector('#shellUpdate');
  function tryUpdate() {
    if (!registration || reloading) return;
    const ready = pending || (registration.waiting && controlled);
    banner.hidden = !ready;
    if (!ready || document.hidden || !canReload() || Date.now() - interacted < 12000 ||
        document.querySelector('dialog[open]') || document.querySelector('#code').value ||
        document.activeElement?.matches('input,select,textarea,[contenteditable]')) return;
    if (pending) {
      reloading = true;
      location.reload();
    } else registration.waiting.postMessage('activate-when-ready');
  }
  const activity = () => { interacted = Date.now(); };
  for (const type of ['keydown','pointerdown','input','scroll']) {
    document.addEventListener(type, activity, {capture:true, passive:true});
  }
  navigator.serviceWorker.addEventListener('controllerchange', () => {
    if (controlled) pending = true;
    controlled = true;
    tryUpdate();
  });
  function check() {
    if (!registration || document.hidden) return;
    tryUpdate();
    if (Date.now() - lastCheck < 60000) return;
    lastCheck = Date.now();
    registration.update().catch(() => { /* Retry when back on home Wi-Fi. */ });
  }
  navigator.serviceWorker.register('/sw.js', {scope:'/', updateViaCache:'none'}).then(reg => {
    registration = reg;
    lastCheck = Date.now();
    tryUpdate();
    document.addEventListener('visibilitychange', check);
    window.addEventListener('online', () => { lastCheck = 0; check(); });
    setInterval(check, 5000);
  }).catch(() => {
    // Private browsing and disabled website storage can disable offline support.
    document.documentElement.classList.add('online-only');
  });
}
