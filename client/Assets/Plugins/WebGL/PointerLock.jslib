// Reports whether the browser currently has pointer lock. The browser releases the lock
// itself on Esc, and Unity's Cursor.lockState does not reliably follow, so the client asks
// the browser directly (see SystemClient.PointerLock).
mergeInto(LibraryManager.library, {
  SystemIsPointerLocked: function () {
    return document.pointerLockElement ? 1 : 0;
  }
});
