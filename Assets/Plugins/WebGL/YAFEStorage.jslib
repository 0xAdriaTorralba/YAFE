// Stores the files of Application.persistentDataPath in IndexedDB.
//
// In the browser build the files live in memory (Emscripten IDBFS) and FS.syncfs copies them to IndexedDB.
// Unity starts that copy on its own after a file is closed, but it does not say when the data is stored.
// YAFEStorageFlush runs the copy and reports the result, so the app knows that the bookmarks survive a reload.
// YAFEStoragePrompt asks for one line of text (bookmark names on phones).
// YAFEStorageCoarsePointer says if the main pointer is a finger (a phone, or a tablet without a mouse).
var YAFEStorageLib = {

  $YAFEStorage: {
    busy: false,       // a copy started here is running
    again: false,      // files changed while that copy was running
    waiting: [],       // [target, method] pairs to call when the next copy is complete
    tries: 0,

    run: function () {
      if (YAFEStorage.busy) { YAFEStorage.again = true; return; }
      YAFEStorage.busy = true;
      YAFEStorage.again = false;
      YAFEStorage.tries = 0;
      YAFEStorage.attempt();
    },

    attempt: function () {
      // Another copy (Unity's own) is running: wait for it, at most 5 s, so two copies do not run together.
      if (typeof FS !== 'undefined' && FS.syncfsRequests > 0 && YAFEStorage.tries < 100) {
        YAFEStorage.tries++;
        setTimeout(YAFEStorage.attempt, 50);
        return;
      }
      var callers = YAFEStorage.waiting;
      YAFEStorage.waiting = [];
      var done = function (err) {
        YAFEStorage.busy = false;
        var result = err ? 'error: ' + err : 'ok';
        for (var i = 0; i < callers.length; i++) {
          try { SendMessage(callers[i][0], callers[i][1], result); } catch (e) { console.warn('[YAFEStorage] ' + e); }
        }
        if (YAFEStorage.again || YAFEStorage.waiting.length > 0) YAFEStorage.run();
      };
      try {
        FS.syncfs(false, done);
      } catch (e) {
        done(e);
      }
    }
  },

  YAFEStorageFlush: function (targetPtr, methodPtr) {
    YAFEStorage.waiting.push([UTF8ToString(targetPtr), UTF8ToString(methodPtr)]);
    YAFEStorage.run();
  },

  // 1 when the main pointer of the device is a finger (CSS media query "pointer: coarse"), else 0.
  YAFEStorageCoarsePointer: function () {
    try {
      return window.matchMedia && window.matchMedia('(pointer: coarse)').matches ? 1 : 0;
    } catch (e) {
      return 0;
    }
  },

  // Text entry with the dialog of the browser, for phones. The Unity 2021.3 manual says that the browser
  // build does not officially support mobile devices, and its pages on input and on browser compatibility
  // describe no on-screen keyboard for the text fields of the app there. So the app does not depend on one.
  // Returns 0 when the user cancels.
  YAFEStoragePrompt: function (messagePtr, valuePtr) {
    var text = null;
    try {
      text = window.prompt(UTF8ToString(messagePtr), UTF8ToString(valuePtr));
    } catch (e) {
      text = null;
    }
    if (text === null || text === undefined) return 0;
    var size = lengthBytesUTF8(text) + 1;
    var buffer = _malloc(size);
    stringToUTF8(text, buffer, size);
    return buffer;
  }
};

autoAddDeps(YAFEStorageLib, '$YAFEStorage');
mergeInto(LibraryManager.library, YAFEStorageLib);
