// Tests of Assets/Plugins/WebGL/YAFEStorage.jslib: two or more tabs of the web version save, and nothing is lost.
// They need Node, not Unity and not a browser.   node --test Scripts/test_storage.js
//
// Each test has one browser storage and some tabs. A tab has its own files in memory and its own copy of the plugin, as
// in the browser. The storage is a small stand-in for IndexedDB: it answers later, runs one transaction at a time, and
// an aborted transaction changes nothing. IDBFS is a stand-in for the one of Emscripten: its copy to the storage makes
// the storage equal to the files of the tab, and its load stops when the directory of a file is not there. A tab with an
// earlier version of the app still uses that copy and that load.
"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");

const PLUGIN = fs.readFileSync(path.join(__dirname, "../Assets/Plugins/WebGL/YAFEStorage.jslib"), "utf8");
const DIR = "/idbfs/0123";
const BOOKMARKS = "bookmarks.json", PALETTES = "palettes.json", SETTINGS = "PlayerPrefs";

// ---------------------------------------------------------------- the browser

const IS_DIR = 0o40777, IS_FILE = 0o100666;
const turn = () => new Promise(setImmediate);
const named = name => Object.assign(new Error("the value is not readable"), { name });
const NO_RESULT = Symbol("the read of the result throws");

class Browser {
  constructor() {
    this.files = new Map();   // path -> { timestamp, mode, contents }
    this.connections = [];
    this.queue = [];
    this.clock = 1000;
    this.failWrites = null;   // the error of each write (a full storage)
    this.missing = false;     // no IndexedDB
    this.transactions = 0;
  }

  open(tab) {
    const browser = this;
    const connection = {
      closed: false,
      transaction() {
        if (this.closed) throw new Error("InvalidStateError: the connection is closed");
        return new Transaction(browser, tab);
      },
    };
    this.connections.push(connection);
    return connection;
  }

  // The browser closes a connection, for example of a tab in the background. The page is not told.
  closeConnections() { for (const c of this.connections) c.closed = true; }

  // The person deletes the data of the site.
  clear() { this.files = new Map(); this.closeConnections(); }

  run() {   // one transaction at a time, in the order of their start
    if (this.active || this.queue.length === 0) return;
    this.active = this.queue.shift();
    this.transactions++;
    this.active.files = new Map(this.files);
    setImmediate(() => this.active.step());
  }
}

class Transaction {
  constructor(browser, tab) {
    this.browser = browser;
    this.tab = tab;
    this.requests = [];
    this.error = null;
    browser.queue.push(this);
    browser.run();
  }

  objectStore() {
    const request = work => {
      if (this.ended) throw new Error("TransactionInactiveError");
      const r = { error: null };
      this.requests.push(() => {
        let result;
        try { result = work(); } catch (e) { this.fail(r, e); return; }
        Object.defineProperty(r, "result", { get() { if (result === NO_RESULT) throw named("InvalidStateError"); return result; } });
        // An exception in a function of the page aborts the transaction (IndexedDB, "fire a success event").
        try {
          if (r.onsuccess) r.onsuccess({ target: r });
        } catch (e) {
          this.error = named("AbortError");
          this.abort();
        }
      });
      return r;
    };
    const write = work => request(() => {
      if (this.browser.failWrites) throw this.browser.failWrites;
      work();
    });
    return {
      get: key => request(() => {
        const file = this.files.get(key);
        if (file && file.damaged === "result") return NO_RESULT;
        if (file && file.damaged) throw named(file.damaged);
        return structuredClone(file);
      }),
      getAllKeys: () => request(() => [...this.files.keys()].sort()),
      put: (value, key) => { const copy = structuredClone(value); return write(() => this.files.set(key, copy)); },
      delete: key => write(() => this.files.delete(key)),
    };
  }

  // A request that fails: the event goes to the request and then to the transaction. The browser aborts the transaction
  // when nobody prevents it.
  fail(r, error) {
    let up = true, prevented = false;
    const event = { target: r, preventDefault() { prevented = true; }, stopPropagation() { up = false; } };
    r.error = error;
    if (r.onerror) r.onerror(event);
    if (up && this.onerror) this.onerror(event);
    if (!prevented) { this.error = error; this.abort(); }
  }

  step() {
    if (this.ended) return;
    const next = this.requests.shift();
    if (next) { next(); setImmediate(() => this.step()); return; }
    this.end(true);
  }

  abort() { if (!this.ended) this.end(false); }

  end(commit) {
    this.ended = true;
    if (commit) this.browser.files = this.files;
    this.browser.active = null;
    setImmediate(() => { const f = commit ? this.oncomplete : this.onabort; if (f && !this.tab.closed) f(); this.browser.run(); });
  }
}

// ---------------------------------------------------------------- one tab

class Tab {
  // version "old": the app before the change (the copy of IDBFS, and the palettes in PlayerPrefs).
  constructor(browser, version) {
    this.browser = browser;
    this.files = new Map();
    this.asked = 0;
    this.answers = [];   // in the order of the calls
    this.mount = { mountpoint: "/idbfs" };
    this.library = {};
    const tab = this;
    this.idbfs = {
      dbs: {}, DB_STORE_NAME: "FILE_DATA",
      getDB(name, callback) {
        const open = tab.idbfs.dbs[name];
        if (!open && browser.missing) { callback(new Error("no IndexedDB")); return; }
        callback(null, open || (tab.idbfs.dbs[name] = browser.open(tab)));
      },
      getLocalSet(mount, callback) {
        const entries = {};
        for (const [p, f] of tab.files) entries[p] = { timestamp: f.timestamp };
        callback(null, { type: "local", entries });
      },
      loadLocalEntry(p, callback) { callback(null, { ...tab.files.get(p) }); },
      storeLocalEntry(p, entry, callback) {
        if (entry.mode !== IS_DIR && entry.mode !== IS_FILE) { callback(new Error("node type not supported")); return; }
        if (entry.mode === IS_FILE && !tab.files.has(path.dirname(p))) { callback(new Error("ENOENT " + p)); return; }
        tab.files.set(p, entry);
        callback(null);
      },
      syncfs(mount, populate, callback) {
        tab.idbfs.getDB(mount.mountpoint, (err, db) => {
          if (err) { callback(err); return; }
          let t, error = null;
          try { t = db.transaction(["FILE_DATA"], "readwrite"); } catch (e) { callback(e); return; }
          const store = t.objectStore("FILE_DATA"), stored = browser.files;
          t.oncomplete = () => callback(error);
          t.onabort = () => callback(t.error);
          if (populate) {
            for (const p of [...stored.keys()].sort()) {
              const r = store.get(p);
              r.onsuccess = () => tab.idbfs.storeLocalEntry(p, structuredClone(r.result), err => { error = error || err; });
              r.onerror = e => { error = error || r.error; e.preventDefault(); };
            }
            return;
          }
          for (const [p, f] of tab.files) {
            const there = stored.get(p);
            if (!there || there.timestamp.getTime() !== f.timestamp.getTime()) store.put(f, p);
          }
          for (const p of stored.keys()) if (!tab.files.has(p)) store.delete(p);
        });
      },
    };
    if (version === "old") return;
    const run = new Function("IDBFS", "FS", "PATH", "UTF8ToString", "SendMessage", "LibraryManager", "autoAddDeps", "mergeInto", "console",
      PLUGIN.replace("autoAddDeps(", "var YAFEStorage = YAFEStorageLib.$YAFEStorage; if (YAFEStorage.install) YAFEStorage.install();\nautoAddDeps("));
    run(this.idbfs, { mkdirTree: p => this.mkdir(p) }, path.posix, text => text || "",
        (target, method, result) => this.answers.push(result), { library: this.library }, () => {},
        (library, items) => Object.assign(library, items), { warn: () => {} });
  }

  mkdir(p) { if (!this.files.has(p)) this.files.set(p, { timestamp: new Date(this.browser.clock++), mode: IS_DIR }); }

  // A new file changes the time of its directory too.
  write(name, contents) {
    const p = `${DIR}/${name}`;
    if (!this.files.has(p)) this.files.get(DIR).timestamp = new Date(this.browser.clock++);
    this.files.set(p, { timestamp: new Date(this.browser.clock++), mode: IS_FILE, contents: new TextEncoder().encode(contents) });
  }

  remove(name) { this.files.delete(`${DIR}/${name}`); }

  read(name) {
    const f = this.files.get(`${DIR}/${name}`);
    return f ? new TextDecoder().decode(f.contents) : null;
  }

  // The copy that Unity starts after PlayerPrefs.Save.
  copy() { return new Promise(done => this.idbfs.syncfs(this.mount, false, done)); }

  // The copy that the app starts. Gives the answer "ok" or "error: ...".
  async flush() {
    if (!this.library.YAFEStorageFlush) return (await this.copy()) || "ok";
    const call = this.asked++;
    this.library.YAFEStorageFlush("YAFE", "OnStorageFlushed");
    for (let turns = 0; this.answers.length <= call && !this.closed; turns++) {
      if (turns > 1000) throw new Error("the plugin does not answer");
      await turn();
    }
    return this.answers[call];
  }

  deletedInAnotherTab(file, key) { return this.library.YAFEStorageDeleted ? this.library.YAFEStorageDeleted(file, key) === 1 : false; }

  note(file, key, note) { if (this.library.YAFEStorageNote) this.library.YAFEStorageNote(file, key, note); }

  set(value) { this.write(SETTINGS, value); return this.copy(); }

  // The app writes the full list of this tab, without the fields that it does not know ("deleted").
  list(file) { const d = JSON.parse(this.read(file) || "{}"); return d.bookmarks || d.palettes || []; }

  writeList(file, entries) {
    this.write(file, JSON.stringify(file === BOOKMARKS ? { version: 1, bookmarks: entries }
                                                       : { format: "yafe-palettes", version: 1, palettes: entries }));
  }

  save(file, entries) { this.writeList(file, entries); return this.flush(); }

  addView(id, name) { return this.save(BOOKMARKS, [view(id, name), ...this.list(BOOKMARKS)]); }
  renameView(id, name) { return this.save(BOOKMARKS, this.list(BOOKMARKS).map(b => (b.id === id ? { ...b, name } : b))); }
  deleteView(id) { this.note(BOOKMARKS, id, "deleted"); return this.save(BOOKMARKS, this.list(BOOKMARKS).filter(b => b.id !== id)); }

  savePalette(name, color) {
    const list = this.list(PALETTES), at = list.findIndex(p => p.name === name);
    if (at >= 0) list[at] = palette(name, color); else list.push(palette(name, color));
    this.note(PALETTES, name, "saved");
    return this.save(PALETTES, list);
  }

  deletePalette(name) { this.note(PALETTES, name, "deleted"); return this.save(PALETTES, this.list(PALETTES).filter(p => p.name !== name)); }

  // The first start after the change: the palettes of the settings go to the palette file (PaletteStore.Load).
  movePalettes(...entries) {
    this.writeList(PALETTES, entries);
    if (this.library.YAFEStorageMoved) this.library.YAFEStorageMoved(`${DIR}/${PALETTES}`);
    return this.flush();
  }

  // The browser cannot read a stored file any more. The error is the name that the request gets:
  //   NotReadableError  the browser lost the data (IndexedDB, "retrieve a value from an object store"). Chromium gives
  //                     it when the file of a large value is missing; a list with pictures is a large value.
  //   UnknownError      Chromium, for a read that can work the next time. Until 2024 it gave DataError in both cases.
  //   "result"          no error: the success event comes, and the read of the result throws. Firefox does that for a
  //                     value that it cannot decode.
  damage(file, error) {
    const p = `${DIR}/${file}`, good = this.browser.files.get(p);
    this.browser.files.set(p, { damaged: error });
    return () => this.browser.files.set(p, good);
  }

  // The page is gone: its transactions stop, and nothing of it runs again.
  close() {
    this.closed = true;
    const mine = [this.browser.active, ...this.browser.queue].filter(t => t && t.tab === this);
    this.browser.queue = this.browser.queue.filter(t => t.tab !== this);
    for (const t of mine) t.abort();
  }
}

// The app starts: it loads the files, and makes its directory when it is not there.
async function start(browser, version) {
  const tab = new Tab(browser, version);
  tab.startError = await new Promise(done => tab.idbfs.syncfs(tab.mount, true, done));
  tab.mkdir(DIR);
  return tab;
}

const view = (id, name) => ({ id, name: name || id, hash: "v=1&t=gpu2d", created: 1, thumb: "" });
const palette = (name, color) => ({ name, stops: [{ pos: 0, color }, { pos: 0.5, color: "#FFFFFF" }] });

// What the next start of the app finds.
const views = async browser => (await start(browser)).list(BOOKMARKS).map(b => b.name);
const palettes = async browser => (await start(browser)).list(PALETTES).map(p => `${p.name} ${p.stops[0].color}`);

// ---------------------------------------------------------------- two tabs

test("one tab: its views, palettes and settings are there at the next start", async () => {
  const browser = new Browser(), a = await start(browser);
  assert.equal(await a.addView("v1"), "ok");
  assert.equal(await a.addView("v2"), "ok");
  assert.equal(await a.savePalette("P", "#000001"), "ok");
  await a.set("150 %");
  assert.deepEqual(await views(browser), ["v2", "v1"], "the newest view is the first one");
  assert.deepEqual(await palettes(browser), ["P #000001"]);
  assert.equal((await start(browser)).read(SETTINGS), "150 %");
});

test("two tabs that save in turn: every view and palette stays", async () => {
  const browser = new Browser(), a = await start(browser), b = await start(browser);
  await a.addView("a1");
  await b.addView("b1");
  await a.addView("a2");
  await b.savePalette("From B", "#0000B1");
  await a.savePalette("From A", "#0000A1");
  await b.addView("b2");
  assert.deepEqual(await views(browser), ["b2", "a2", "b1", "a1"]);
  assert.deepEqual(await palettes(browser), ["From B #0000B1", "From A #0000A1"]);
});

test("a changed setting in one tab does not remove the work of the other tab", async () => {
  const browser = new Browser(), a = await start(browser), b = await start(browser);
  await a.addView("a1");
  await a.savePalette("From A", "#0000A1");
  await b.set("language ca");
  assert.deepEqual(await views(browser), ["a1"]);
  assert.deepEqual(await palettes(browser), ["From A #0000A1"]);
  const c = await start(browser);
  await a.addView("a2");
  const stored = browser.files.get(`${DIR}/${BOOKMARKS}`);
  await c.set("language es");
  assert.equal(browser.files.get(`${DIR}/${BOOKMARKS}`), stored, "a tab that has nothing to add does not write the list again");
});

test("two tabs that save at the same moment", async () => {
  const browser = new Browser(), a = await start(browser), b = await start(browser);
  const answers = await Promise.all([a.addView("a1"), b.addView("b1"), a.savePalette("P", "#0000A1"), b.set("x"), a.addView("a2")]);
  assert.deepEqual(answers.filter(x => x), ["ok", "ok", "ok", "ok"]);
  assert.deepEqual((await views(browser)).sort(), ["a1", "a2", "b1"]);
  assert.deepEqual(await palettes(browser), ["P #0000A1"]);
});

test("a tab in the background for a long time saves with its old list", async () => {
  const browser = new Browser(), first = await start(browser);
  await first.addView("old1");
  await first.addView("old2");
  const background = await start(browser);
  for (let i = 0; i < 5; i++) await (await start(browser)).addView("new" + i);
  await (await start(browser)).deleteView("old1");
  await (await start(browser)).renameView("old2", "renamed");
  // The browser closed the connection of the tab.
  browser.closeConnections();
  assert.equal(await background.addView("late"), "ok");
  assert.deepEqual(await views(browser), ["late", "new4", "new3", "new2", "new1", "new0", "renamed"]);
});

test("a tab that closes while it saves: the storage has the list from before or from after the save", async () => {
  let before = 0, afterSave = 0;
  for (let steps = 0; steps < 30; steps++) {
    const browser = new Browser(), other = await start(browser), closing = await start(browser);
    await other.addView("other");
    closing.addView("closing");
    for (let i = 0; i < steps; i++) await turn();
    closing.close();
    const found = (await views(browser)).join();
    assert.ok(found === "other" || found === "closing,other", found);
    if (found === "other") before++; else afterSave++;
    assert.equal(await other.addView("next"), "ok", "the other tab can still save");
  }
  assert.ok(before > 0 && afterSave > 0, `the tab closed before (${before}) and after (${afterSave}) the end of the copy`);
});

test("a change during a copy goes to the storage with the next copy, and both calls get an answer", async () => {
  const browser = new Browser(), a = await start(browser);
  const first = a.addView("v1");
  for (let i = 0; i < 3; i++) await turn();
  assert.deepEqual(a.answers, [], "the first copy is running");
  const second = a.addView("v2"), third = a.savePalette("P", "#000001");
  assert.equal(await first, "ok");
  browser.failWrites = new Error("QuotaExceededError");
  await Promise.all([second, third]);
  assert.deepEqual(a.answers.map(x => x.slice(0, 5)), ["ok", "error", "error"], "the first answer is only for the first call");
  browser.failWrites = null;
  assert.equal(await a.flush(), "ok");
  assert.deepEqual(await views(browser), ["v2", "v1"]);
  assert.deepEqual(await palettes(browser), ["P #000001"]);
});

test("a palette that changes again during its first copy is one palette", async () => {
  const browser = new Browser(), a = await start(browser);
  const first = a.savePalette("P", "#000001");
  for (let i = 0; i < 3; i++) await turn();
  await a.savePalette("P", "#000002");
  await first;
  assert.deepEqual(await palettes(browser), ["P #000002"]);
});

test("an error in the middle of a copy: nothing of the copy is stored, and the answer is an error", async () => {
  const browser = new Browser(), a = await start(browser), load = a.idbfs.loadLocalEntry;
  await a.set("before");
  a.write(SETTINGS, "after");
  a.write("not-readable", "");
  a.idbfs.loadLocalEntry = (p, callback) => (p.endsWith("not-readable") ? callback(new Error("EIO")) : load(p, callback));
  assert.equal(await a.flush(), "error: Error: EIO");
  assert.equal((await start(browser)).read(SETTINGS), "before");
});

test("other files: a tab removes only what it removed itself", async () => {
  const browser = new Browser(), a = await start(browser);
  a.write("mine.txt", "1");
  await a.copy();
  const b = await start(browser);
  b.write("other.txt", "2");
  await b.copy();
  a.remove("mine.txt");
  await a.copy();
  const next = await start(browser);
  assert.equal(next.read("mine.txt"), null);
  assert.equal(next.read("other.txt"), "2");
});

test("no lock API is used", () => {
  assert.doesNotMatch(PLUGIN, /navigator\.locks|BroadcastChannel|localStorage/);
});

// ---------------------------------------------------------------- deleted, renamed, changed

test("a view that is deleted in one tab does not come back from the other tab", async () => {
  const browser = new Browser(), a = await start(browser);
  await a.addView("keep");
  await a.addView("gone");
  const b = await start(browser);
  await a.deleteView("gone");
  await b.addView("b1");
  assert.deepEqual(await views(browser), ["b1", "keep"], "the other tab saves another view");
  await b.renameView("gone", "gone, with another name");
  assert.deepEqual(await views(browser), ["b1", "keep"], "the other tab changes the deleted view, or adds its picture");
  await b.set("x");
  await a.addView("a1");
  assert.deepEqual(await views(browser), ["a1", "b1", "keep"]);
});

test("a view that is deleted in tab B and then renamed in tab A: tab A can say that it was deleted", async () => {
  for (let turns = 0; turns < 12; turns++) {   // the rename comes alone (0), or during another copy of tab A
    const browser = new Browser(), a = await start(browser);
    await a.addView("keep");
    await a.addView("gone");
    const b = await start(browser);
    assert.equal(await a.renameView("gone", "stored name"), "ok");
    assert.equal(a.deletedInAnotherTab(BOOKMARKS, "gone"), false, "nobody deleted it yet: \"Renamed\" is right");
    await b.deleteView("gone");
    const setting = turns > 0 ? a.set("x") : null;
    for (let i = 0; i < turns; i++) await turn();
    assert.equal(await a.renameView("gone", "new name"), "ok");
    assert.equal(a.deletedInAnotherTab(BOOKMARKS, "gone"), true, `renamed ${turns} turns after the start of a copy`);
    assert.equal(a.deletedInAnotherTab(BOOKMARKS, "keep"), false);
    await setting;
    assert.deepEqual(await views(browser), ["keep"], "the delete stays");
    assert.equal(await a.save(BOOKMARKS, a.list(BOOKMARKS).filter(v => v.id !== "gone")), "ok");   // the app takes it out of its list
    assert.deepEqual(await views(browser), ["keep"]);
  }
});

test("a view that a tab does not list, and did not delete, stays", async () => {
  const browser = new Browser();
  await (await start(browser)).addView("v1");
  const b = await start(browser);
  await b.save(BOOKMARKS, [view("v2")]);   // the app left v1 out: it could not read it, or the list was full
  assert.deepEqual(await views(browser), ["v2", "v1"]);
});

test("a delete counts one time: an entry that is saved again after it can be left out of a list", async () => {
  const browser = new Browser(), a = await start(browser);
  await a.savePalette("P", "#000001");
  await a.deletePalette("P");
  await a.savePalette("P", "#000002");
  assert.equal(JSON.parse((await start(browser)).read(PALETTES)).deleted, undefined, "it is not a deleted name any more");
  await a.save(PALETTES, [palette("Q", "#000003")]);
  assert.deepEqual(await palettes(browser), ["P #000002", "Q #000003"]);
  await a.deletePalette("Q");
  const b = await start(browser);   // its file in memory has "deleted"
  await a.savePalette("Q", "#000003");
  await b.set("x");
  assert.equal(JSON.parse((await start(browser)).read(PALETTES)).deleted, undefined, "also not after a copy of a tab that loaded it");
  a.deletePalette("Q");
  await a.savePalette("Q", "#000004");
  assert.deepEqual(await palettes(browser), ["P #000002", "Q #000004"], "deleted and saved again before the copy");
});

test("a save counts one time: the next save of another palette does not bring back what another tab deleted", async () => {
  const browser = new Browser(), a = await start(browser);
  await a.savePalette("P", "#000001");
  await (await start(browser)).deletePalette("P");
  await a.savePalette("Q", "#000002");
  assert.deepEqual(await palettes(browser), ["Q #000002"]);
});

test("a delete that could not be stored is stored by the next copy", async () => {
  const browser = new Browser(), a = await start(browser);
  await a.addView("v1");
  browser.failWrites = new Error("QuotaExceededError");
  assert.match(await a.deleteView("v1"), /^error: /);
  browser.failWrites = null;
  assert.equal(await a.set("x"), null);
  assert.deepEqual(await views(browser), []);
});

test("a palette that is deleted while a copy of it fails: the newer action counts", async () => {
  const browser = new Browser(), a = await start(browser);
  await a.savePalette("P", "#000001");
  browser.failWrites = new Error("QuotaExceededError");
  const first = a.savePalette("P", "#000002");
  for (let i = 0; i < 3; i++) await turn();
  const second = a.deletePalette("P");
  assert.match(await first, /^error: /);
  assert.match(await second, /^error: /);
  browser.failWrites = null;
  assert.equal(await a.flush(), "ok");
  assert.deepEqual(await palettes(browser), []);
});

test("a deleted palette does not come back; a new one can have its name", async () => {
  const browser = new Browser(), a = await start(browser);
  await a.savePalette("Sunset", "#000001");
  await a.savePalette("Other", "#000002");
  const b = await start(browser);
  await a.deletePalette("Sunset");
  await b.savePalette("From B", "#0000B1");
  assert.deepEqual(await palettes(browser), ["Other #000002", "From B #0000B1"]);
  await a.savePalette("sunset", "#000003");
  await b.savePalette("From B", "#0000B2");
  assert.deepEqual(await palettes(browser), ["Other #000002", "From B #0000B2", "sunset #000003"]);
  await a.deletePalette("Other");
  await a.deletePalette("sunset");
  await b.deletePalette("From B");
  assert.deepEqual(await palettes(browser), [], "all deleted");
});

test("the same new palette name in two tabs: both palettes stay, and each tab goes on with its own", async () => {
  const browser = new Browser(), a = await start(browser), b = await start(browser);
  await a.savePalette("Palette 1", "#0000A1");
  await b.savePalette("Palette 1", "#0000B1");
  assert.deepEqual(await palettes(browser), ["Palette 1 #0000A1", "Palette 1 2 #0000B1"]);
  await b.savePalette("Palette 1", "#0000B2");
  await a.savePalette("Palette 1", "#0000A2");
  assert.deepEqual(await palettes(browser), ["Palette 1 #0000A2", "Palette 1 2 #0000B2"], "no third palette");
  await b.deletePalette("Palette 1");
  assert.deepEqual(await palettes(browser), ["Palette 1 #0000A2"], "tab B deletes its own palette");
});

test("the same palette in two tabs with the same colours is one palette", async () => {
  const browser = new Browser(), a = await start(browser), b = await start(browser);
  await a.savePalette("P", "#000001");
  await b.savePalette("P", "#000001");
  assert.deepEqual(await palettes(browser), ["P #000001"]);
});

test("a stored palette that both tabs change: both results stay", async () => {
  const browser = new Browser();
  await (await start(browser)).savePalette("A name with the full 32 letters.", "#000001");
  const a = await start(browser), b = await start(browser);
  await a.savePalette("A name with the full 32 letters.", "#0000A1");
  await b.savePalette("A name with the full 32 letters.", "#0000B1");
  assert.deepEqual(await palettes(browser), ["A name with the full 32 letters. #0000A1", "A name with the full 32 letter 2 #0000B1"]);
  await b.deletePalette("A name with the full 32 letters.");
  assert.equal((await palettes(browser)).length, 1);
});

test("the free name for the second palette is not the name of another palette", async () => {
  const browser = new Browser(), a = await start(browser), b = await start(browser);
  await a.savePalette("P", "#0000A1");
  await b.save(PALETTES, [palette("P", "#0000B1"), palette("P 2", "#0000B2")]);
  assert.deepEqual((await palettes(browser)).sort(), ["P #0000A1", "P 2 #0000B2", "P 3 #0000B1"]);
});

test("the free name is not the name that another palette of this tab had in the storage", async () => {
  const browser = new Browser(), a = await start(browser), b = await start(browser);
  const same = "A name that has thirty letters";   // two names of 32 letters that are equal without the last two
  await a.save(PALETTES, [palette(same + " x", "#0000A1"), palette(same + " y", "#0000A2")]);
  await b.savePalette(same + " x", "#0000B1");
  await (await start(browser)).deletePalette(same + " 2");
  await b.savePalette(same + " y", "#0000B2");
  assert.deepEqual(await palettes(browser), [same + " x #0000A1", same + " y #0000A2", same + " 3 #0000B2"]);
});

test("a palette that is stored as \"P 2\", and a new palette \"P 2\" in the same tab: both stay", async () => {
  const browser = new Browser(), a = await start(browser), b = await start(browser);
  await a.savePalette("P", "#0000A1");
  await b.savePalette("P", "#0000B1");
  await b.savePalette("P 2", "#0000B1");
  assert.deepEqual(await palettes(browser), ["P #0000A1", "P 2 #0000B1", "P 2 2 #0000B1"], "also with the same colours");
  await b.savePalette("P", "#0000B3");
  await b.savePalette("P 2", "#0000B4");
  assert.deepEqual(await palettes(browser), ["P #0000A1", "P 2 #0000B3", "P 2 2 #0000B4"], "each one changes its own");
});

test("a palette that is deleted in one tab, and that the user saves again in the other tab without a change, is stored", async () => {
  const browser = new Browser();
  await (await start(browser)).savePalette("P", "#000001");
  const a = await start(browser), b = await start(browser);
  await a.deletePalette("P");
  await b.savePalette("Q", "#000002");
  assert.deepEqual(await palettes(browser), ["Q #000002"], "a save of another palette does not bring it back");
  assert.equal(await b.savePalette("P", "#000001"), "ok");
  assert.deepEqual(await palettes(browser), ["Q #000002", "P #000001"]);
});

test("a delete does not remove a palette that the other tab changed after that", async () => {
  const browser = new Browser();
  await (await start(browser)).savePalette("P", "#000001");
  const a = await start(browser), b = await start(browser);
  await a.savePalette("P", "#0000A1");
  await b.deletePalette("P");
  assert.deepEqual(await palettes(browser), ["P #0000A1"]);
});

test("names that are words of JavaScript are only names", async () => {
  const browser = new Browser(), a = await start(browser), b = await start(browser);
  await a.savePalette("__proto__", "#000001");
  await b.savePalette("constructor", "#000002");
  assert.deepEqual(await palettes(browser), ["__proto__ #000001", "constructor #000002"]);
});

// ---------------------------------------------------------------- an earlier version of the app

test("data of an earlier version is readable, and the first save keeps it", async () => {
  const browser = new Browser(), old = await start(browser, "old");
  await old.addView("old1");
  await old.addView("old2");
  await old.set("palettes and settings");
  const now = await start(browser);
  assert.deepEqual(now.list(BOOKMARKS).map(b => b.name), ["old2", "old1"]);
  assert.equal(now.read(SETTINGS), "palettes and settings");
  await now.addView("new");
  assert.deepEqual(await views(browser), ["new", "old2", "old1"]);
  assert.deepEqual((await start(browser, "old")).list(BOOKMARKS).length, 3, "the earlier version reads the new file");
});

test("a tab of the earlier version that is still open: what it removes, and what comes back", async () => {
  const browser = new Browser();
  await (await start(browser)).addView("before");
  const old = await start(browser, "old"), now = await start(browser);
  await now.addView("new1");
  await now.savePalette("P", "#000001");
  await old.set("a setting");
  assert.deepEqual(await views(browser), ["before"], "LOST until the new tab saves: the old tab puts its own files back");
  assert.deepEqual(await palettes(browser), [], "LOST until the new tab saves: the old tab does not know the palette file");
  await old.addView("from the old tab");
  await now.set("another setting");
  assert.deepEqual((await views(browser)).sort(), ["before", "from the old tab", "new1"], "the next copy of the new tab puts its views back");
  assert.deepEqual(await palettes(browser), ["P #000001"], "and its palettes, also when the copy is for something else");
});

test("a tab of the earlier version that is still open: deletes can come back", async () => {
  const browser = new Browser(), first = await start(browser);
  await first.addView("v1");
  await first.addView("v2");
  const old = await start(browser, "old"), now = await start(browser);
  await now.deleteView("v1");
  await old.set("a setting");
  await now.set("another setting");
  assert.deepEqual(await views(browser), ["v2", "v1"], "deleted in the new tab: the old tab puts it back");
  await old.deleteView("v2");
  await now.addView("v3");
  assert.deepEqual((await views(browser)).sort(), ["v1", "v2", "v3"], "deleted in the old tab: the new tab puts it back");
});

test("the first start reads the old palettes one time: a second tab does not bring back what was deleted or changed", async () => {
  const browser = new Browser();
  await (await start(browser, "old")).set("the settings, with the palettes X, Y and Z");
  const old = [palette("X", "#000001"), palette("Y", "#000002"), palette("Z", "#000003")];
  const a = await start(browser), b = await start(browser);   // both start before the palette file is there
  await a.movePalettes(...old);
  await a.deletePalette("X");
  await a.savePalette("Y", "#0000A2");
  assert.equal(await b.movePalettes(...old), "ok");
  assert.deepEqual(await palettes(browser), ["Y #0000A2", "Z #000003"]);
  await b.savePalette("Z", "#0000B3");
  assert.deepEqual(await palettes(browser), ["Y #0000A2", "Z #0000B3"], "and its next save changes only its own palette");
});

test("the same when the second tab moves the old palettes during a copy of its settings", async () => {
  const old = [palette("X", "#000001"), palette("Y", "#000002")];
  for (let turns = 0; turns < 12; turns++) {
    const browser = new Browser(), a = await start(browser), b = await start(browser);
    await a.movePalettes(...old);
    await a.deletePalette("X");
    const setting = b.set("x");
    for (let i = 0; i < turns; i++) await turn();
    await b.movePalettes(...old);
    await setting;
    assert.deepEqual(await palettes(browser), ["Y #000002"], `the move came ${turns} turns after the start of the copy`);
  }
});

// ---------------------------------------------------------------- no storage, full storage

test("without IndexedDB the answer is an error", async () => {
  const browser = new Browser();
  browser.missing = true;
  const a = await start(browser);
  assert.match(await a.addView("v1"), /^error: /);
});

test("a full storage: the answer is an error, the stored data stays, and the next good save has everything", async () => {
  const browser = new Browser(), a = await start(browser);
  await a.addView("v1");
  browser.failWrites = new Error("QuotaExceededError");
  assert.equal(await a.addView("v2"), "error: Error: QuotaExceededError");
  assert.deepEqual(await views(browser), ["v1"]);
  browser.failWrites = null;
  assert.equal(await a.addView("v3"), "ok");
  assert.deepEqual(await views(browser), ["v3", "v2", "v1"]);
});

test("the stored files could not be loaded at the start: this tab does not replace them", async () => {
  const browser = new Browser();
  await (await start(browser)).addView("v1");
  browser.missing = true;
  const a = await start(browser);
  browser.missing = false;
  assert.match(await a.addView("v2"), /^error: /);
  assert.deepEqual(await views(browser), ["v1"]);
});

test("the person deletes the data of the site while a tab is open: the next save stores all of this tab", async () => {
  const browser = new Browser(), a = await start(browser);
  await a.addView("v1");
  await a.savePalette("P", "#000001");
  await a.set("the settings file is there");
  browser.clear();
  assert.equal(await a.set("x"), null);
  assert.deepEqual(await views(browser), ["v1"]);
  assert.deepEqual(await palettes(browser), ["P #000001"]);
  assert.equal((await start(browser, "old")).startError, null, "the directory is stored too");
  const next = await start(browser);
  assert.equal(next.startError, null);
  assert.equal(await next.addView("v2"), "ok", "the next start can save");
  assert.deepEqual(await views(browser), ["v2", "v1"]);
});

test("a stored entry that is not usable does not stop the load of the other ones, or a save", async () => {
  const browser = new Browser();
  await (await start(browser)).addView("v1");
  browser.files.set(`${DIR}/a-link`, { timestamp: new Date(1), mode: 0o120777 });
  browser.files.delete(DIR);   // a file without its directory
  const a = await start(browser);
  assert.equal(a.startError, null);
  assert.deepEqual(a.list(BOOKMARKS).map(b => b.name), ["v1"]);
  assert.equal(await a.addView("v2"), "ok");
  assert.deepEqual(await views(browser), ["v2", "v1"]);
});

test("the browser cannot read one stored file: the start, the other files and the next saves work", async () => {
  const browser = new Browser(), before = await start(browser);
  await before.addView("lost");
  await before.savePalette("P", "#000001");
  await before.set("150 %");
  before.damage(BOOKMARKS, "NotReadableError");
  const a = await start(browser);
  assert.equal(a.startError, null);
  assert.equal(a.read(SETTINGS), "150 %");
  assert.equal(await a.set("200 %"), null);
  assert.equal(await a.addView("v1"), "ok");
  assert.deepEqual(await views(browser), ["v1"]);
  assert.deepEqual(await palettes(browser), ["P #000001"]);
});

test("a stored list is damaged while a tab is open: its next copy stores the list again", async () => {
  const browser = new Browser(), a = await start(browser);
  await a.addView("v1");
  a.damage(BOOKMARKS, "NotReadableError");
  assert.equal(await a.set("x"), null);
  assert.deepEqual(await views(browser), ["v1"]);
});

test("a stored list that cannot be read for another reason is not replaced", async () => {
  for (const error of ["UnknownError", "DataError", "result"]) {
    const browser = new Browser(), a = await start(browser), b = await start(browser);
    await a.addView("a1");
    const repair = a.damage(BOOKMARKS, error);
    assert.match(await b.addView("b1"), /^error: /, error);
    repair();
    assert.deepEqual(await views(browser), ["a1"], error);
    assert.equal(await b.flush(), "ok", error);
    assert.deepEqual(await views(browser), ["b1", "a1"], error);
  }
});

test("a stored value that gives no result, or an empty one, does not stop the start", async () => {
  for (const damaged of ["result", null]) {   // null: WebKit gives it for a value that it cannot decode
    const browser = new Browser(), before = await start(browser), stored = `${DIR}/${BOOKMARKS}`;
    await before.addView("lost");
    await before.savePalette("P", "#000001");
    await before.set("150 %");
    if (damaged) before.damage(BOOKMARKS, damaged); else browser.files.set(stored, null);
    const a = await start(browser);
    assert.equal(a.startError, null, `the start, with ${damaged}`);
    assert.equal(a.read(SETTINGS), "150 %");
    assert.deepEqual(a.list(PALETTES).map(p => p.name), ["P"]);
    assert.equal(await a.set("200 %"), null, "a setting is stored");
    if (damaged) {
      assert.match(await a.addView("v1"), /^error: /, "the list can be a good one: it is not replaced");
      assert.deepEqual(browser.files.get(stored), { damaged });
    } else {
      assert.equal(await a.addView("v1"), "ok");
      assert.deepEqual(await views(browser), ["v1"]);
    }
    assert.equal((await start(browser)).read(SETTINGS), "200 %");
  }
});

test("a stored list that is not readable is replaced by the list of the tab", async () => {
  const browser = new Browser(), a = await start(browser);
  await a.addView("v1");
  const stored = browser.files.get(`${DIR}/${BOOKMARKS}`);
  browser.files.set(`${DIR}/${BOOKMARKS}`, { ...stored, timestamp: new Date(1), contents: new TextEncoder().encode("{ not a list") });
  assert.equal(await a.addView("v2"), "ok");
  assert.deepEqual(await views(browser), ["v2", "v1"]);
});

test("the answer never comes inside the call", async () => {
  const browser = new Browser();
  browser.missing = true;
  const a = await start(browser);
  a.library.YAFEStorageFlush("YAFE", "OnStorageFlushed");
  assert.deepEqual(a.answers, []);
});

test("nothing changed: no write", async () => {
  const browser = new Browser(), a = await start(browser);
  await a.addView("v1");
  const count = browser.transactions;
  assert.equal(await a.flush(), "ok");
  await a.copy();
  assert.equal(browser.transactions, count);
});
