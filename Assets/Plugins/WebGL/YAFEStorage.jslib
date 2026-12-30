// Stores the files of Application.persistentDataPath in IndexedDB.
//
// In the browser build the files live in memory (Emscripten IDBFS), and IDBFS copies them from and to IndexedDB. Both
// copies are here and not in IDBFS: the copy of IDBFS makes the storage equal to the files of one tab, so each tab removed
// the views and palettes that another tab had saved after this tab started.
//  - A tab writes only the files that it changed after its last copy (and the ones that are not in the storage any more),
//    and removes only files that it removed itself.
//  - The lists of saved work (bookmarks.json and palettes.json) are merged: a tab adds, changes and deletes its own
//    entries in the list that is stored at that moment. The file also has the keys of the deleted entries ("deleted"),
//    so an entry that is deleted in one tab does not come back from another tab.
//  - Read, merge and write are one IndexedDB transaction. The browser runs the write transactions of all tabs one after
//    the other, so there is no lock to take or to lose. A tab that closes during a copy leaves the storage as it was.
//
// YAFEStorageFlush runs the copy and reports the result, so the app knows that the bookmarks survive a reload.
// YAFEStorageNote and YAFEStorageMoved say what the list alone does not show, see BookmarkBridge.
// YAFEStorageDeleted says if another tab deleted an entry.
// YAFEStoragePrompt asks for one line of text (bookmark names on phones).
// YAFEStorageCoarsePointer says if the main pointer is a finger (a phone, or a tablet without a mouse).
var YAFEStorageLib = {

  $YAFEStorage__deps: ['$IDBFS', '$FS', '$PATH'],
  $YAFEStorage__postset: 'YAFEStorage.install();',
  $YAFEStorage: {
    // The lists of saved work: the name of the list in the file, and the field that identifies an entry (its key).
    //   first   a new entry goes to the top
    //   copies  two different entries with one name both stay, the second one as "Name 2". A bookmark needs no copy:
    //           its id is unique and its view never changes, only its name and picture.
    lists: {
      'bookmarks.json': { list: 'bookmarks', field: 'id', first: true, copies: false },
      'palettes.json': { list: 'palettes', field: 'name', first: false, copies: true }
    },
    maxName: 32,        // PaletteGradient.MaxNameLength
    maxDeleted: 500,    // keys in "deleted", the newest ones

    mount: null,
    base: null,         // Map: path -> the file as this tab loaded or stored it last; null = the storage was not loaded
                        //   time     its time in memory
                        //   seen     a list: the time in the storage when this tab looked at it last
                        //   entries  a list: see merge
    moved: {},          // path of a list that the app made from old data -> its entries, see YAFEStorageMoved
    notes: {},          // file name -> Map: key -> 'deleted' or 'saved' (by the user in this tab, after the last copy)
    busy: false,        // a copy is running
    waiting: [],        // functions to call when the next copy is complete

    // Every copy of the app and of Unity (PlayerPrefs) calls IDBFS.syncfs.
    install: function () {
      IDBFS.syncfs = function (mount, populate, callback) {
        YAFEStorage.mount = mount;
        if (populate) YAFEStorage.load(callback); else YAFEStorage.store(callback);
      };
    },

    // One transaction: start(store, step) makes its requests, and step(work) is a handler for a request. An error in any
    // step stops the transaction, and nothing of it is stored. ended(error or null) comes one time, at the end.
    open: function (mode, start, ended, again) {
      var name = YAFEStorage.mount.mountpoint;
      IDBFS.getDB(name, function (err, db) {
        if (err) { ended(err); return; }
        var transaction, error = null;
        try {
          transaction = db.transaction([IDBFS.DB_STORE_NAME], mode);
        } catch (e) {
          // The browser can close the connection of a tab that is in the background for a long time: open a new one.
          delete IDBFS.dbs[name];
          if (again) ended(e); else YAFEStorage.open(mode, start, ended, true);
          return;
        }
        function fail(e) {
          if (error) return;
          error = e || new Error('unknown error');
          try { transaction.abort(); } catch (x) {}   // it can be at its end already
        }
        function step(work) {
          return function (event) {
            if (error) return;
            try { work(event); } catch (e) { fail(e); }
          };
        }
        transaction.oncomplete = function () { ended(null); };
        transaction.onabort = function () {
          ended(error || transaction.error || new Error('the browser stopped the copy'));
        };
        transaction.onerror = function (event) { event.preventDefault(); fail(event.target.error); };
        step(function () { start(transaction.objectStore(IDBFS.DB_STORE_NAME), step); })();
      });
    },

    // The browser cannot read one entry: that is not an error of the whole transaction.
    skip: function (event, path) {
      event.preventDefault();
      event.stopPropagation();
      console.warn('[YAFEStorage] the browser cannot read ' + path + ': ' + event.target.error);
    },

    // The start of the app: the files of the storage go to memory. One entry that is not readable or not usable, or a
    // file without the entry of its directory, does not stop the other ones.
    load: function (callback) {
      var files = new Map();
      YAFEStorage.open('readonly', function (store, step) {
        store.getAllKeys().onsuccess = step(function (event) {
          event.target.result.forEach(function (path) {
            var request = store.get(path);
            request.onsuccess = function () {
              // The read of the result can throw: Firefox gives the success event also for a value that it cannot decode
              // (IDBRequest::SetResult). An exception that leaves this function aborts the transaction, and nothing loads.
              try {
                files.set(path, request.result);
              } catch (e) {
                console.warn('[YAFEStorage] the browser cannot read ' + path + ': ' + e);
              }
            };
            request.onerror = function (event) { YAFEStorage.skip(event, path); };
          });
        });
      }, function (err) {
        if (err) { callback(err); return; }
        files.forEach(function (file, path) {
          try {
            FS.mkdirTree(PATH.dirname(path));
            IDBFS.storeLocalEntry(path, file, function (err) { if (err) throw err; });
          } catch (e) {
            console.warn('[YAFEStorage] ' + path + ' was not loaded: ' + e);
          }
        });
        var times = YAFEStorage.times();
        YAFEStorage.base = new Map();
        times.forEach(function (time, path) {
          YAFEStorage.base.set(path, { time: time, seen: time, entries: YAFEStorage.entries(path) });
        });
        callback(null);
      });
    },

    // One copy at a time in this tab. It starts after the current frame, so it has every change of that frame, and the
    // answer never comes inside the call. A call during a copy gets the next copy.
    store: function (callback) {
      YAFEStorage.waiting.push(callback);
      if (YAFEStorage.busy) return;
      YAFEStorage.busy = true;
      Promise.resolve().then(YAFEStorage.next);   // not setTimeout: a tab in the background waits 1 s or longer for it
    },

    next: function () {
      var callbacks = YAFEStorage.waiting;
      YAFEStorage.waiting = [];
      YAFEStorage.write(function (err) {
        callbacks.forEach(function (callback) { callback(err); });
        if (YAFEStorage.waiting.length > 0) YAFEStorage.next(); else YAFEStorage.busy = false;
      });
    },

    // Writes the changes of this tab. done(null) when they are stored; done(error) when nothing of them is stored: they
    // stay changes, and the next copy has them too.
    write: function (done) {
      var base = YAFEStorage.base, after = new Map(), noted = {};
      // Without the stored files this tab does not know what it would replace.
      if (!base) { done(new Error('the stored files were not loaded at the start')); return; }
      var now = YAFEStorage.times(), same = now.size === base.size;
      now.forEach(function (time, path) { if (!base.has(path) || base.get(path).time !== time) same = false; });
      if (same) { done(null); return; }

      YAFEStorage.open('readwrite', function (store, step) {
        store.getAllKeys().onsuccess = step(function (event) {
          var paths = new Set(event.target.result);
          // From here to the end of this function the files are the ones of one moment. They can change after it.
          YAFEStorage.times().forEach(function (time, path) {
            var known = base.get(path), name = PATH.basename(path), list = YAFEStorage.lists[name];
            // Missing in the storage: the person deleted the data of the site, or a tab with an earlier version removed it.
            var changed = !known || known.time !== time || !paths.has(path);
            var file = { time: time, seen: known ? known.seen : 0,
                         entries: known ? known.entries : YAFEStorage.moved[path] || new Map() };
            after.set(path, file);
            if (!list) {
              if (changed) store.put(YAFEStorage.file(path), path);
              return;
            }
            // The notes belong to a list that the app wrote after them.
            var mine = YAFEStorage.file(path), notes = new Map();
            mine['contents'] = mine['contents'].slice();
            if (changed && YAFEStorage.notes[name]) {
              notes = noted[name] = YAFEStorage.notes[name];
              YAFEStorage.notes[name] = new Map();
            }
            var request = store.get(path), stored;
            request.onsuccess = step(function () { stored = request.result; compare(); });
            request.onerror = function (event) {
              // The browser lost the data of the entry: the list of this tab replaces it. The name of that error is
              // NotReadableError (IndexedDB, "retrieve a value from an object store"; Chromium gives it when the file of a
              // large value is missing). With any other error the copy stops, because the stored list can be a good one.
              if (request.error.name !== 'NotReadableError') return;
              YAFEStorage.skip(event, path);
              step(compare)();
            };
            function compare() {
              var seen = stored ? stored['timestamp'].getTime() : 0;
              if (!changed && seen === file.seen) return;
              var data = YAFEStorage.read(list, mine);
              if (!data) { if (changed) store.put(mine, path); return; }
              // A stored list that is not readable is replaced. The app made a copy of it at the start (BookmarkFile).
              var there = stored && YAFEStorage.read(list, stored) || {};
              var merged = YAFEStorage.merge(list, there, data[list.list], file.entries, notes);
              file.entries = merged.known;
              file.seen = seen;
              data[list.list] = merged.entries;
              if (merged.deleted.length > 0) data['deleted'] = merged.deleted; else delete data['deleted'];
              var text = JSON.stringify(data);
              if (stored && text === new TextDecoder().decode(stored['contents'])) return;
              mine['contents'] = new TextEncoder().encode(text);
              store.put(mine, path);
              file.seen = time;
            }
          });
          base.forEach(function (known, path) { if (!after.has(path)) store.delete(path); });
        });
      }, function (err) {
        if (!err) YAFEStorage.base = after;
        else Object.keys(noted).forEach(function (name) {
          YAFEStorage.notes[name].forEach(function (note, key) { noted[name].set(key, note); });
          YAFEStorage.notes[name] = noted[name];
        });
        done(err);
      });
    },

    // ---- the files in memory; these functions of IDBFS answer at once ----

    times: function () {
      var times = new Map();
      IDBFS.getLocalSet(YAFEStorage.mount, function (err, local) {
        if (err) throw err;
        Object.keys(local.entries).forEach(function (path) { times.set(path, local.entries[path]['timestamp'].getTime()); });
      });
      return times;
    },

    file: function (path) {
      var result;
      IDBFS.loadLocalEntry(path, function (err, file) { if (err) throw err; result = file; });
      return result;
    },

    // ---- the lists ----

    // The JSON data of a list file, or null when it is not such a list.
    read: function (list, file) {
      try {
        var data = JSON.parse(new TextDecoder().decode(file['contents']));
        data[list.list] = data[list.list].filter(function (entry) { return entry && typeof entry === 'object'; });
        return data;
      } catch (e) {
        return null;
      }
    },

    // The entries of a list file in memory as the known entries (see merge).
    entries: function (path) {
      var list = YAFEStorage.lists[PATH.basename(path)], entries = new Map();
      var data = list ? YAFEStorage.read(list, YAFEStorage.file(path)) : null;
      if (data) data[list.list].forEach(function (entry) {
        var key = String(entry[list.field]), text = JSON.stringify(entry);
        entries.set(key, { text: text, name: key, stored: text });
      });
      return entries;
    },

    // Puts the changes of this tab in the stored list.
    //   stored  the data in the storage now
    //   mine    the entries of this tab
    //   known   Map: key -> { text, name, stored }, the entries as this tab loaded or stored them last. 'name' and 'stored'
    //           are the key and the text in the storage: after a copy "Name 2" they are not the ones of this tab.
    //           'deleted': another tab deleted it, and it stays deleted (see YAFEStorageDeleted).
    //   notes   Map: key -> 'deleted' or 'saved'
    merge: function (list, stored, mine, known, notes) {
      var entries = (stored[list.list] || []).slice();
      var deleted = new Set(Array.isArray(stored['deleted']) ? stored['deleted'] : []);
      var after = new Map(), own = new Set(), owner = new Map();   // owner: name in the storage -> key in this tab
      function keyOf(entry) { return String(entry[list.field]); }
      function find(name) { return entries.findIndex(function (entry) { return keyOf(entry) === name; }); }
      function named(entry, name) {
        var copy = Object.assign({}, entry);
        copy[list.field] = name;
        return copy;
      }
      mine.forEach(function (entry) { own.add(keyOf(entry)); });

      known.forEach(function (old, key) {
        if (own.has(key)) { owner.set(old.name, key); return; }
        // A list without an entry does not delete it: the app can leave out an entry that it cannot read or show.
        if (notes.get(key) !== 'deleted') return;
        var at = find(old.name);
        // A palette that another tab changed after this tab saw it stays.
        if (at >= 0 && list.copies && JSON.stringify(entries[at]) !== old.stored) return;
        if (at >= 0) entries.splice(at, 1);
        deleted.add(old.name);
      });

      (list.first ? mine.slice().reverse() : mine).forEach(function (entry) {
        var key = keyOf(entry), text = JSON.stringify(entry), old = known.get(key);
        var changed = !old || old.text !== text || notes.get(key) === 'saved';
        var name = old ? old.name : key, copy = named(entry, name), at = find(name);
        // The entry in the storage is another one of this tab, a copy "Name 2".
        var taken = owner.has(name) && owner.get(name) !== key;
        // Not changed in this tab: the stored entry stays as another tab left it.
        // Deleted in another tab: it stays deleted. Only a palette that the user saves again is new work.
        // Missing and not deleted (a tab with an earlier version of the app removed it): this tab puts it back.
        if (!taken && (at >= 0 ? !changed : deleted.has(name) && !(changed && list.copies))) {
          if (old) after.set(key, { text: old.text, name: old.name, stored: old.stored, deleted: at < 0 });
          return;
        }
        var there = at >= 0 ? JSON.stringify(entries[at]) : '';
        if (list.copies && (taken || at >= 0 && there !== JSON.stringify(copy) && !(old && there === old.stored))) {
          // Another tab saved other colours under this name: both stay.
          var n = 2;
          do {
            var end = ' ' + n++;
            name = key.slice(0, YAFEStorage.maxName - end.length).trimEnd() + end;
            at = find(name);
          } while (at >= 0 || own.has(name) || owner.has(name));
          copy = named(entry, name);
        }
        if (at >= 0) entries[at] = copy;
        else if (list.first) entries.unshift(copy);
        else entries.push(copy);
        deleted.delete(name);
        owner.set(name, key);
        after.set(key, { text: text, name: name, stored: JSON.stringify(copy) });
      });
      return { entries: entries, deleted: Array.from(deleted).slice(-YAFEStorage.maxDeleted), known: after };
    }
  },

  // Without a target nobody waits for the result.
  YAFEStorageFlush: function (targetPtr, methodPtr) {
    var target = UTF8ToString(targetPtr), method = UTF8ToString(methodPtr);
    YAFEStorage.store(function (err) {
      if (!target) return;
      try { SendMessage(target, method, err ? 'error: ' + err : 'ok'); } catch (e) { console.warn('[YAFEStorage] ' + e); }
    });
  },

  YAFEStorageNote: function (filePtr, keyPtr, notePtr) {
    var file = UTF8ToString(filePtr);
    if (!YAFEStorage.notes[file]) YAFEStorage.notes[file] = new Map();
    YAFEStorage.notes[file].set(UTF8ToString(keyPtr), UTF8ToString(notePtr));
  },

  // The file is new in this tab, but its entries are not new work: they count as known in the first copy of the file.
  YAFEStorageMoved: function (pathPtr) {
    var path = UTF8ToString(pathPtr);
    YAFEStorage.moved[path] = YAFEStorage.entries(path);
  },

  // 1 when the last copy of this tab found that another tab had deleted this entry, so a change of it is not stored.
  YAFEStorageDeleted: function (filePtr, keyPtr) {
    var file = UTF8ToString(filePtr), key = UTF8ToString(keyPtr), deleted = 0;
    if (YAFEStorage.base) YAFEStorage.base.forEach(function (known, path) {
      var entry = PATH.basename(path) === file && known.entries.get(key);
      if (entry && entry.deleted) deleted = 1;
    });
    return deleted;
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
