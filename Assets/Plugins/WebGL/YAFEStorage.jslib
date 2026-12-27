// Stores the files of Application.persistentDataPath in IndexedDB.
//
// In the browser build the files live in memory (Emscripten IDBFS). IDBFS copies them from IndexedDB at the start. The
// copy back is here (YAFEStorage.store) and not in IDBFS: the one of IDBFS makes the storage equal to the files of one
// tab, so each tab removed the views and palettes that another tab had saved after this tab started.
//  - A tab writes only the files that it changed after its last copy, and removes only files that it removed itself.
//  - The lists of saved work (bookmarks.json and palettes.json) are merged: a tab adds, changes and deletes its own
//    entries in the list that is stored at that moment. The file also has the keys of the deleted entries ("deleted"),
//    so an entry that is deleted in one tab does not come back from another tab.
//  - Read, merge and write are one IndexedDB transaction. The browser runs the write transactions of all tabs one after
//    the other, so there is no lock to take or to lose. A tab that closes during a copy leaves the storage as it was.
//
// YAFEStorageFlush runs the copy and reports the result, so the app knows that the bookmarks survive a reload.
// YAFEStorageForget says that the user deleted an entry. A list without an entry does not delete it: the app can also
// leave out an entry that it cannot read or show.
// YAFEStoragePrompt asks for one line of text (bookmark names on phones).
// YAFEStorageCoarsePointer says if the main pointer is a finger (a phone, or a tablet without a mouse).
var YAFEStorageLib = {

  $YAFEStorage__deps: ['$IDBFS', '$PATH'],
  $YAFEStorage__postset: 'YAFEStorage.install();',
  $YAFEStorage: {
    // The lists of saved work: the name of the list in the file, and the field that identifies an entry.
    //   first   a new entry goes to the top
    //   copies  two different entries with one name both stay, the second one as "Name 2". A bookmark needs no copy:
    //           its id is unique and its view never changes, only its name and picture.
    lists: {
      'bookmarks.json': {
        list: 'bookmarks', field: 'id', first: true, copies: false,
        fold: function (id) { return id; }
      },
      'palettes.json': {
        list: 'palettes', field: 'name', first: false, copies: true,
        fold: function (name) { return name.toLowerCase(); }   // PaletteStore.IndexOf: upper and lower case are equal
      }
    },
    maxName: 32,        // PaletteGradient.MaxNameLength
    maxDeleted: 500,    // keys in "deleted", the newest ones

    mount: null,
    loaded: false,      // the files of the storage are in memory
    base: null,         // Map: path -> { time, entries }, the files as this tab loaded or stored them last (entries: see merge)
    forgotten: {},      // file name -> the keys that the user deleted in this tab
    busy: false,        // a copy is running
    waiting: [],        // functions to call when the next copy is complete

    // Every copy of the app and of Unity (PlayerPrefs) calls IDBFS.syncfs.
    install: function () {
      var syncfs = IDBFS.syncfs;
      IDBFS.syncfs = function (mount, populate, callback) {
        YAFEStorage.mount = mount;
        if (!populate) { YAFEStorage.store(callback); return; }
        syncfs(mount, true, function (err) {
          if (!err) YAFEStorage.remember();
          callback(err);
        });
      };
    },

    remember: function () {
      IDBFS.getLocalSet(YAFEStorage.mount, function (err, local) {   // answers at once
        if (err) return;
        YAFEStorage.base = new Map();
        Object.keys(local.entries).forEach(function (path) {
          var known = { time: local.entries[path]['timestamp'].getTime(), entries: new Map() };
          var list = YAFEStorage.lists[PATH.basename(path)];
          if (list) IDBFS.loadLocalEntry(path, function (err, file) {
            var data = err ? null : YAFEStorage.read(list, file);
            if (data) data[list.list].forEach(function (entry) {
              var text = JSON.stringify(entry);
              known.entries.set(YAFEStorage.key(list, entry), { text: text, name: String(entry[list.field]), stored: text });
            });
          });
          YAFEStorage.base.set(path, known);
        });
        YAFEStorage.loaded = true;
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
      YAFEStorage.write(false, function (err) {
        callbacks.forEach(function (callback) { callback(err); });
        if (YAFEStorage.waiting.length > 0) YAFEStorage.next(); else YAFEStorage.busy = false;
      });
    },

    // Writes the changes of this tab. done(null) when they are stored; done(error) when nothing of them is stored: they
    // stay changes, and the next copy has them too.
    write: function (reopened, done) {
      // Without the stored files this tab does not know what it would replace.
      if (!YAFEStorage.loaded) { done(new Error('the stored files were not loaded at the start')); return; }
      var mount = YAFEStorage.mount;
      IDBFS.getDB(mount.mountpoint, function (err, db) {
        if (err) { done(err); return; }
        IDBFS.getLocalSet(mount, function (err, local) {   // answers at once
          if (err) { done(err); return; }
          var base = YAFEStorage.base, after = new Map(), changed = [], removed = [];
          Object.keys(local.entries).forEach(function (path) {
            var time = local.entries[path]['timestamp'].getTime(), known = base.get(path);
            if (!known || known.time !== time) changed.push(path);
            after.set(path, { time: time, entries: known ? known.entries : new Map() });
          });
          base.forEach(function (known, path) { if (!after.has(path)) removed.push(path); });
          if (changed.length + removed.length === 0) { done(null); return; }

          var transaction, store, error = null;
          try {
            transaction = db.transaction([IDBFS.DB_STORE_NAME], 'readwrite');
            store = transaction.objectStore(IDBFS.DB_STORE_NAME);
          } catch (e) {
            // The browser can close the connection of a tab that is in the background for a long time: open a new one.
            delete IDBFS.dbs[mount.mountpoint];
            if (reopened) done(e); else YAFEStorage.write(true, done);
            return;
          }
          transaction.oncomplete = function () { YAFEStorage.base = after; done(null); };
          transaction.onabort = function () {
            done(error || transaction.error || new Error('the browser stopped the copy'));
          };
          // All or nothing: an error in one step stops the transaction.
          function step(work) {
            if (error) return;
            try { work(); } catch (e) { error = e; transaction.abort(); }
          }
          changed.forEach(function (path) {
            step(function () {
              IDBFS.loadLocalEntry(path, function (err, file) {   // answers at once
                if (err) throw err;
                var name = PATH.basename(path), list = YAFEStorage.lists[name];
                var data = list ? YAFEStorage.read(list, file) : null;
                if (!data) { store.put(file, path); return; }
                // The files can change before the browser answers: from here on, only 'data' and 'file' are used.
                var forgotten = YAFEStorage.forgotten[name] || new Set();
                data[list.list].forEach(function (entry) { forgotten.delete(YAFEStorage.key(list, entry)); });
                store.get(path).onsuccess = function (event) {
                  step(function () {
                    var there = event.target.result, stored = there ? YAFEStorage.read(list, there) : null;
                    // A stored list that is not readable is replaced. The app made a copy of it at the start (BookmarkFile).
                    var known = after.get(path);
                    var merged = YAFEStorage.merge(list, stored || {}, data[list.list], known.entries, forgotten);
                    known.entries = merged.known;
                    data[list.list] = merged.entries;
                    if (merged.deleted.length > 0) data['deleted'] = merged.deleted;
                    file['contents'] = new TextEncoder().encode(JSON.stringify(data));
                    store.put(file, path);
                  });
                };
              });
            });
          });
          removed.forEach(function (path) { step(function () { store.delete(path); }); });
        });
      });
    },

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

    key: function (list, entry) { return list.fold(String(entry[list.field])); },

    // Puts the changes of this tab in the stored list.
    //   stored     the data in the storage now
    //   mine       the entries of this tab
    //   known      key -> { text, name, stored }: the entries as this tab loaded or stored them last. 'name' and 'stored'
    //              are the name and the text in the storage: after a copy "Name 2" they are not the ones of this tab.
    //   forgotten  the keys that the user deleted in this tab
    merge: function (list, stored, mine, known, forgotten) {
      var entries = (stored[list.list] || []).slice();
      var deleted = new Set(Array.isArray(stored['deleted']) ? stored['deleted'] : []);
      var after = new Map(), own = new Set();
      function find(name) {
        return entries.findIndex(function (entry) { return YAFEStorage.key(list, entry) === list.fold(name); });
      }
      function named(entry, name) {
        var copy = Object.assign({}, entry);
        copy[list.field] = name;
        return copy;
      }
      mine.forEach(function (entry) { own.add(YAFEStorage.key(list, entry)); });

      known.forEach(function (old, key) {
        if (own.has(key) || !forgotten.has(key)) return;
        var at = find(old.name);
        // A palette that another tab changed after this tab saw it stays.
        if (at >= 0 && list.copies && JSON.stringify(entries[at]) !== old.stored) return;
        if (at >= 0) entries.splice(at, 1);
        deleted.add(list.fold(old.name));
      });

      (list.first ? mine.slice().reverse() : mine).forEach(function (entry) {
        var key = YAFEStorage.key(list, entry), text = JSON.stringify(entry), old = known.get(key);
        var changed = !old || old.text !== text;
        var name = old && list.fold(old.name) !== key ? old.name : String(entry[list.field]);
        var copy = named(entry, name), at = find(name);
        // Not changed in this tab: the stored entry stays as another tab left it.
        // Deleted in another tab: it stays deleted. Only a palette with new colours is new work.
        // Missing and not deleted (a tab with an earlier version of the app removed it): this tab puts it back.
        if (at >= 0 ? !changed : deleted.has(list.fold(name)) && !(changed && list.copies)) {
          if (old) after.set(key, old);
          return;
        }
        if (at >= 0 && list.copies) {
          var there = JSON.stringify(entries[at]);
          if (there !== JSON.stringify(copy) && !(old && there === old.stored)) {
            // Another tab saved other colours under this name: both stay.
            for (var n = 2; at >= 0 || own.has(list.fold(name)); n++) {
              var end = ' ' + n;
              name = String(entry[list.field]).slice(0, YAFEStorage.maxName - end.length).trimEnd() + end;
              at = find(name);
            }
            copy = named(entry, name);
          }
        }
        if (at >= 0) entries[at] = copy;
        else if (list.first) entries.unshift(copy);
        else entries.push(copy);
        deleted.delete(list.fold(name));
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

  YAFEStorageForget: function (filePtr, keyPtr) {
    var file = UTF8ToString(filePtr), list = YAFEStorage.lists[file];
    if (!YAFEStorage.forgotten[file]) YAFEStorage.forgotten[file] = new Set();
    YAFEStorage.forgotten[file].add(list.fold(UTF8ToString(keyPtr)));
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
