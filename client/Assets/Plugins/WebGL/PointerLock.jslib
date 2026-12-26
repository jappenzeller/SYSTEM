// Reports whether the browser currently has pointer lock. The browser releases the lock
// itself on Esc, and Unity's Cursor.lockState does not reliably follow, so the client asks
// the browser directly (see SystemClient.PointerLock).
// Visuals pass 3:
// - SystemRequestPointerLockOnNextInput arms a one-shot listener that requests pointer lock on
//   the next key or mouse release (a user gesture, which browsers require), so closing a panel
//   with its key re-locks the cursor in WebGL too.
// - SystemCancelPointerLock disarms it and releases the lock (a panel needs the cursor).
// - SystemInstallFullscreenKeyboardLock: while the page is fullscreen, Keyboard Lock keeps Esc
//   for the game (Chrome; leaving fullscreen then takes a long Esc press). Without it, Esc
//   (the panels' close key) also leaves fullscreen.
var SystemPointerLockLib = {
  $SystemPointerLockState: { listener: null, installed: false },

  SystemIsPointerLocked: function () {
    return document.pointerLockElement ? 1 : 0;
  },

  SystemRequestPointerLockOnNextInput__deps: ['$SystemPointerLockState'],
  SystemRequestPointerLockOnNextInput: function () {
    var canvas = Module.canvas || document.querySelector("canvas");
    if (!canvas || document.pointerLockElement || SystemPointerLockState.listener) return;
    var once = function () {
      document.removeEventListener("keyup", once, true);
      document.removeEventListener("mouseup", once, true);
      SystemPointerLockState.listener = null;
      if (!document.pointerLockElement && canvas.requestPointerLock) {
        try { canvas.requestPointerLock(); } catch (e) { }
      }
    };
    SystemPointerLockState.listener = once;
    document.addEventListener("keyup", once, true);
    document.addEventListener("mouseup", once, true);
  },

  SystemCancelPointerLock__deps: ['$SystemPointerLockState'],
  SystemCancelPointerLock: function () {
    var l = SystemPointerLockState.listener;
    if (l) {
      document.removeEventListener("keyup", l, true);
      document.removeEventListener("mouseup", l, true);
      SystemPointerLockState.listener = null;
    }
    if (document.pointerLockElement && document.exitPointerLock) document.exitPointerLock();
  },

  SystemInstallFullscreenKeyboardLock__deps: ['$SystemPointerLockState'],
  SystemInstallFullscreenKeyboardLock: function () {
    if (SystemPointerLockState.installed) return;
    SystemPointerLockState.installed = true;
    document.addEventListener("fullscreenchange", function () {
      var kb = navigator.keyboard;
      if (!kb || !kb.lock) return;
      if (document.fullscreenElement) kb.lock(["Escape"]).catch(function () { });
      else if (kb.unlock) kb.unlock();
    });
  }
};
autoAddDeps(SystemPointerLockLib, '$SystemPointerLockState');
mergeInto(LibraryManager.library, SystemPointerLockLib);
