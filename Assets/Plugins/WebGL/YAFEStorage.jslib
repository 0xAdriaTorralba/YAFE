// Stores the files of Application.persistentDataPath in IndexedDB.
//
// In the browser build the files live in memory (Emscripten IDBFS) and FS.syncfs copies them to IndexedDB.
// Unity starts that copy on its own after a file is closed, but it does not say when the data is stored.
// YAFEStorageFlush runs the copy and reports the result, so the app knows that the bookmarks survive a reload.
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
  }
};

autoAddDeps(YAFEStorageLib, '$YAFEStorage');
mergeInto(LibraryManager.library, YAFEStorageLib);
