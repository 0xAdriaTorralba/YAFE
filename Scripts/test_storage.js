// Tests of Assets/Plugins/WebGL/YAFEStorage.jslib: two or more tabs of the web version save, and nothing is lost.
// They need Node, not Unity and not a browser.   node --test Scripts/test_storage.js
//
// Each test has one browser storage and some tabs. A tab has its own files in memory and its own copy of the plugin, as
// in the browser. The storage is a small stand-in for IndexedDB: it answers later, runs one write transaction at a time,
// and an aborted transaction changes nothing. IDBFS is a stand-in for the one of Emscripten: its copy to the storage
// makes the storage equal to the files of the tab. A tab with an earlier version of the app still uses that copy.
"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");

const PLUGIN = fs.readFileSync(path.join(__dirname, "../Assets/Plugins/WebGL/YAFEStorage.jslib"), "utf8");
const DIR = "/idbfs/0123";
const BOOKMARKS = "bookmarks.json", PALETTES = "palettes.json", SETTINGS = "PlayerPrefs";

// ---------------------------------------------------------------- the browser

class Browser {
  constructor() {
    this.files = new Map();   // path -> { timestamp, mode, contents }
    this.queue = [];
    this.clock = 1000;
    this.failWrites = null;   // the error of each write (a full storage)
    this.transactions = 0;
  }

  open() {
    const browser = this;
    return {
      closed: false,
      transaction(stores, mode) {
        if (this.closed) throw new Error("InvalidStateError: the connection is closed");
        return new Transaction(browser);
      },
    };
  }

  run() {   // one transaction at a time, in the order of their start
    if (this.active || this.queue.length === 0) return;
    this.active = this.queue.shift();
    this.transactions++;
    this.active.files = new Map(this.files);
    setImmediate(() => this.active.step());
  }
}

class Transaction {
  constructor(browser) {
    this.browser = browser;
    this.requests = [];
    this.error = null;
    browser.queue.push(this);
    browser.run();
  }

  objectStore() {
    const request = work => {
      if (this.ended) throw new Error("TransactionInactiveError");
      const r = {};
      this.requests.push(() => { r.result = work(); if (r.onsuccess) r.onsuccess({ target: r }); });
      return r;
    };
    const write = work => request(() => {
      if (this.browser.failWrites) { this.error = this.browser.failWrites; this.abort(); return; }
      work();
    });
    return {
      get: key => request(() => this.files.get(key)),
      put: (value, key) => { const copy = structuredClone(value); return write(() => this.files.set(key, copy)); },
      delete: key => write(() => this.files.delete(key)),
    };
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
    setImmediate(() => { const f = commit ? this.oncomplete : this.onabort; if (f && !this.gone) f(); this.browser.run(); });
  }
}

// ---------------------------------------------------------------- one tab

class Tab {
  // version "old": the app before the change (the copy of IDBFS, and the palettes in PlayerPrefs).
  constructor(browser, version) {
    this.browser = browser;
    this.files = new Map();
    this.answers = [];
    const tab = this;
    this.idbfs = {
      dbs: {}, DB_STORE_NAME: "FILE_DATA",
      getDB(name, callback) {
        if (browser.missing) { callback(new Error("no IndexedDB")); return; }
        callback(null, tab.idbfs.dbs[name] || (tab.idbfs.dbs[name] = browser.open()));
      },
      getLocalSet(mount, callback) {
        const entries = {};
        for (const [p, f] of tab.files) entries[p] = { timestamp: f.timestamp };
        callback(null, { type: "local", entries });
      },
      loadLocalEntry(p, callback) { callback(null, { ...tab.files.get(p) }); },
      syncfs(mount, populate, callback) {
        tab.idbfs.getDB(mount.mountpoint, (err, db) => {
          if (err) { callback(err); return; }
          if (populate) { tab.files = structuredClone(browser.files); callback(null); return; }
          const t = db.transaction(["FILE_DATA"], "readwrite"), store = t.objectStore("FILE_DATA");
          for (const [p, f] of tab.files) {
            const there = browser.files.get(p);
            if (!there || there.timestamp.getTime() !== f.timestamp.getTime()) store.put(f, p);
          }
          for (const p of browser.files.keys()) if (!tab.files.has(p)) store.delete(p);
          t.oncomplete = () => callback(null);
          t.onabort = () => callback(t.error);
        });
      },
    };
    this.library = {};
    if (version !== "old") {
      const run = new Function("IDBFS", "PATH", "UTF8ToString", "SendMessage", "LibraryManager", "autoAddDeps", "mergeInto",
        PLUGIN.replace("autoAddDeps(", "var YAFEStorage = YAFEStorageLib.$YAFEStorage; if (YAFEStorage.install) YAFEStorage.install();\nautoAddDeps("));
      run(this.idbfs, { basename: p => p.slice(p.lastIndexOf("/") + 1) }, text => text || "",
          (target, method, result) => this.answers.push(result), { library: this.library }, () => {},
          (library, items) => Object.assign(library, items));
    }
    this.mount = { mountpoint: "/idbfs" };
    this.idbfs.syncfs(this.mount, true, err => { this.startError = err; });
  }

  write(name, contents) {
    this.files.set(`${DIR}/${name}`, { timestamp: new Date(this.browser.clock++), mode: 33206, contents: new TextEncoder().encode(contents) });
  }

  read(name) {
    const f = this.files.get(`${DIR}/${name}`);
    return f ? new TextDecoder().decode(f.contents) : null;
  }

  // The copy that Unity starts after PlayerPrefs.Save.
  copy() { return new Promise(done => this.idbfs.syncfs(this.mount, false, done)); }

  // The copy that the app starts. Gives the answer "ok" or "error: ...".
  async flush() {
    if (!this.library.YAFEStorageFlush) return (await this.copy()) || "ok";
    const count = this.answers.length;
    this.library.YAFEStorageFlush("YAFE", "OnStorageFlushed");
    while (this.answers.length === count && !this.closed) await new Promise(setImmediate);
    return this.answers[count];
  }

  forget(file, key) { if (this.library.YAFEStorageForget) this.library.YAFEStorageForget(file, key); }

  set(value) { this.write(SETTINGS, value); return this.copy(); }

  // The app writes the full list of this tab, without the fields that it does not know ("deleted").
  list(file) { const d = JSON.parse(this.read(file) || "{}"); return d.bookmarks || d.palettes || []; }

  save(file, entries) {
    this.write(file, JSON.stringify(file === BOOKMARKS ? { version: 1, bookmarks: entries }
                                                       : { format: "yafe-palettes", version: 1, palettes: entries }));
    return this.flush();
  }

  addView(id, name) { return this.save(BOOKMARKS, [view(id, name), ...this.list(BOOKMARKS)]); }
  renameView(id, name) { return this.save(BOOKMARKS, this.list(BOOKMARKS).map(b => (b.id === id ? { ...b, name } : b))); }
  deleteView(id) { this.forget(BOOKMARKS, id); return this.save(BOOKMARKS, this.list(BOOKMARKS).filter(b => b.id !== id)); }

  savePalette(name, color) {
    const list = this.list(PALETTES), at = list.findIndex(p => p.name === name);
    if (at >= 0) list[at] = palette(name, color); else list.push(palette(name, color));
    return this.save(PALETTES, list);
  }

  deletePalette(name) { this.forget(PALETTES, name); return this.save(PALETTES, this.list(PALETTES).filter(p => p.name !== name)); }

  // The page is gone: its transactions stop, and nothing of it runs again.
  close() {
    this.closed = true;
    for (const t of [this.browser.active, ...this.browser.queue]) if (t) { t.gone = true; t.abort(); }
    this.browser.queue = this.browser.queue.filter(t => !t.gone);
  }
}

const view = (id, name) => ({ id, name: name || id, hash: "v=1&t=gpu2d", created: 1, thumb: "" });
const palette = (name, color) => ({ name, stops: [{ pos: 0, color }, { pos: 0.5, color: "#FFFFFF" }] });

// What the next start of the app finds.
const views = browser => new Tab(browser).list(BOOKMARKS).map(b => b.name);
const palettes = browser => new Tab(browser).list(PALETTES).map(p => `${p.name} ${p.stops[0].color}`);

// ---------------------------------------------------------------- two tabs

test("one tab: its views, palettes and settings are there at the next start", async () => {
  const browser = new Browser(), a = new Tab(browser);
  assert.equal(await a.addView("v1"), "ok");
  assert.equal(await a.addView("v2"), "ok");
  assert.equal(await a.savePalette("P", "#000001"), "ok");
  await a.set("150 %");
  assert.deepEqual(views(browser), ["v2", "v1"], "the newest view is the first one");
  assert.deepEqual(palettes(browser), ["P #000001"]);
  assert.equal(new Tab(browser).read(SETTINGS), "150 %");
});

test("two tabs that save in turn: every view and palette stays", async () => {
  const browser = new Browser(), a = new Tab(browser), b = new Tab(browser);
  await a.addView("a1");
  await b.addView("b1");
  await a.addView("a2");
  await b.savePalette("From B", "#0000B1");
  await a.savePalette("From A", "#0000A1");
  await b.addView("b2");
  assert.deepEqual(views(browser), ["b2", "a2", "b1", "a1"]);
  assert.deepEqual(palettes(browser), ["From B #0000B1", "From A #0000A1"]);
});

test("a changed setting in one tab does not remove the work of the other tab", async () => {
  const browser = new Browser(), a = new Tab(browser), b = new Tab(browser);
  await a.addView("a1");
  await a.savePalette("From A", "#0000A1");
  await b.set("language ca");
  assert.deepEqual(views(browser), ["a1"]);
  assert.deepEqual(palettes(browser), ["From A #0000A1"]);
});

test("two tabs that save at the same moment", async () => {
  const browser = new Browser(), a = new Tab(browser), b = new Tab(browser);
  const answers = await Promise.all([a.addView("a1"), b.addView("b1"), a.savePalette("P", "#0000A1"), b.set("x"), a.addView("a2")]);
  assert.deepEqual(answers.filter(x => x), ["ok", "ok", "ok", "ok"]);
  assert.deepEqual(views(browser).sort(), ["a1", "a2", "b1"]);
  assert.deepEqual(palettes(browser), ["P #0000A1"]);
});

test("a tab in the background for a long time saves with its old list", async () => {
  const browser = new Browser(), first = new Tab(browser);
  await first.addView("old1");
  await first.addView("old2");
  const background = new Tab(browser);
  for (let i = 0; i < 5; i++) await new Tab(browser).addView("new" + i);
  await new Tab(browser).deleteView("old1");
  await new Tab(browser).renameView("old2", "renamed");
  // The browser closed the connection of the tab.
  for (const db of Object.values(background.idbfs.dbs)) db.closed = true;
  assert.equal(await background.addView("late"), "ok");
  assert.deepEqual(views(browser), ["late", "new4", "new3", "new2", "new1", "new0", "renamed"]);
});

test("a tab that closes while it saves: the storage has the list from before or from after the save", async () => {
  let before = 0, afterSave = 0;
  for (let steps = 0; steps < 12; steps++) {
    const browser = new Browser(), other = new Tab(browser), closing = new Tab(browser);
    await other.addView("other");
    closing.addView("closing");
    for (let i = 0; i < steps; i++) await new Promise(setImmediate);
    closing.close();
    const found = views(browser).join();
    assert.ok(found === "other" || found === "closing,other", found);
    if (found === "other") before++; else afterSave++;
    assert.equal(await other.addView("next"), "ok", "the other tab can still save");
  }
  assert.ok(before > 0 && afterSave > 0, `the tab closed before (${before}) and after (${afterSave}) the end of the copy`);
});

test("no lock API is used", () => {
  assert.doesNotMatch(PLUGIN, /navigator\.locks|BroadcastChannel|localStorage/);
});

// ---------------------------------------------------------------- deleted, renamed, changed

test("a view that is deleted in one tab does not come back from the other tab", async () => {
  const browser = new Browser(), a = new Tab(browser);
  await a.addView("keep");
  await a.addView("gone");
  const b = new Tab(browser);
  await a.deleteView("gone");
  await b.addView("b1");
  assert.deepEqual(views(browser), ["b1", "keep"], "the other tab saves another view");
  await b.renameView("gone", "gone, with another name");
  assert.deepEqual(views(browser), ["b1", "keep"], "the other tab changes the deleted view, or adds its picture");
  await b.set("x");
  await a.addView("a1");
  assert.deepEqual(views(browser), ["a1", "b1", "keep"]);
});

test("a view that a tab does not list, and did not delete, stays", async () => {
  const browser = new Browser();
  await new Tab(browser).addView("v1");
  const b = new Tab(browser);
  await b.save(BOOKMARKS, [view("v2")]);   // the app left v1 out: it could not read it, or the list was full
  assert.deepEqual(views(browser), ["v2", "v1"]);
});

test("a deleted palette does not come back; a new one can have its name", async () => {
  const browser = new Browser(), a = new Tab(browser);
  await a.savePalette("Sunset", "#000001");
  await a.savePalette("Other", "#000002");
  const b = new Tab(browser);
  await a.deletePalette("Sunset");
  await b.savePalette("From B", "#0000B1");
  assert.deepEqual(palettes(browser), ["Other #000002", "From B #0000B1"]);
  await a.savePalette("sunset", "#000003");
  await b.savePalette("From B", "#0000B2");
  assert.deepEqual(palettes(browser), ["Other #000002", "From B #0000B2", "sunset #000003"]);
  await a.deletePalette("Other");
  await a.deletePalette("sunset");
  await b.deletePalette("From B");
  assert.deepEqual(palettes(browser), [], "all deleted");
});

test("the same new palette name in two tabs: both palettes stay, and each tab goes on with its own", async () => {
  const browser = new Browser(), a = new Tab(browser), b = new Tab(browser);
  await a.savePalette("Palette 1", "#0000A1");
  await b.savePalette("Palette 1", "#0000B1");
  assert.deepEqual(palettes(browser), ["Palette 1 #0000A1", "Palette 1 2 #0000B1"]);
  await b.savePalette("Palette 1", "#0000B2");
  await a.savePalette("Palette 1", "#0000A2");
  assert.deepEqual(palettes(browser), ["Palette 1 #0000A2", "Palette 1 2 #0000B2"], "no third palette");
  await b.deletePalette("Palette 1");
  assert.deepEqual(palettes(browser), ["Palette 1 #0000A2"], "tab B deletes its own palette");
});

test("the same palette in two tabs with the same colours is one palette", async () => {
  const browser = new Browser(), a = new Tab(browser), b = new Tab(browser);
  await a.savePalette("P", "#000001");
  await b.savePalette("P", "#000001");
  assert.deepEqual(palettes(browser), ["P #000001"]);
});

test("a stored palette that both tabs change: both results stay", async () => {
  const browser = new Browser();
  await new Tab(browser).savePalette("A name with the full 32 letters.", "#000001");
  const a = new Tab(browser), b = new Tab(browser);
  await a.savePalette("A name with the full 32 letters.", "#0000A1");
  await b.savePalette("A name with the full 32 letters.", "#0000B1");
  assert.deepEqual(palettes(browser), ["A name with the full 32 letters. #0000A1", "A name with the full 32 letter 2 #0000B1"]);
  await b.deletePalette("A name with the full 32 letters.");
  assert.equal(palettes(browser).length, 1);
});

test("a delete does not remove a palette that the other tab changed after that", async () => {
  const browser = new Browser();
  await new Tab(browser).savePalette("P", "#000001");
  const a = new Tab(browser), b = new Tab(browser);
  await a.savePalette("P", "#0000A1");
  await b.deletePalette("P");
  assert.deepEqual(palettes(browser), ["P #0000A1"]);
});

test("names that are words of JavaScript are only names", async () => {
  const browser = new Browser(), a = new Tab(browser), b = new Tab(browser);
  await a.savePalette("__proto__", "#000001");
  await b.savePalette("constructor", "#000002");
  assert.deepEqual(palettes(browser), ["__proto__ #000001", "constructor #000002"]);
});

// ---------------------------------------------------------------- an earlier version of the app

test("data of an earlier version is readable, and the first save keeps it", async () => {
  const browser = new Browser(), old = new Tab(browser, "old");
  await old.addView("old1");
  await old.addView("old2");
  await old.set("palettes and settings");
  const now = new Tab(browser);
  assert.deepEqual(now.list(BOOKMARKS).map(b => b.name), ["old2", "old1"]);
  assert.equal(now.read(SETTINGS), "palettes and settings");
  await now.addView("new");
  assert.deepEqual(views(browser), ["new", "old2", "old1"]);
  assert.deepEqual(new Tab(browser, "old").list(BOOKMARKS).length, 3, "the earlier version reads the new file");
});

test("a tab of the earlier version that is still open: what it removes, and what comes back", async () => {
  const browser = new Browser();
  await new Tab(browser).addView("before");
  const old = new Tab(browser, "old"), now = new Tab(browser);
  await now.addView("new1");
  await now.savePalette("P", "#000001");
  await old.set("a setting");
  assert.deepEqual(views(browser), ["before"], "LOST until the new tab saves: the old tab puts its own files back");
  assert.deepEqual(palettes(browser), [], "LOST until the new tab saves: the old tab does not know the palette file");
  await old.addView("from the old tab");
  await now.addView("new2");
  await now.savePalette("Q", "#000002");
  assert.deepEqual(views(browser).sort(), ["before", "from the old tab", "new1", "new2"], "the next save of the new tab puts its views back");
  assert.deepEqual(palettes(browser), ["P #000001", "Q #000002"]);
});

// ---------------------------------------------------------------- no storage, full storage

test("without IndexedDB the answer is an error", async () => {
  const browser = new Browser();
  browser.missing = true;
  const a = new Tab(browser);
  assert.match(await a.addView("v1"), /^error: /);
});

test("a full storage: the answer is an error, the stored data stays, and the next good save has everything", async () => {
  const browser = new Browser(), a = new Tab(browser);
  await a.addView("v1");
  browser.failWrites = new Error("QuotaExceededError");
  assert.equal(await a.addView("v2"), "error: Error: QuotaExceededError");
  assert.deepEqual(views(browser), ["v1"]);
  browser.failWrites = null;
  assert.equal(await a.addView("v3"), "ok");
  assert.deepEqual(views(browser), ["v3", "v2", "v1"]);
});

test("the stored files could not be loaded at the start: this tab does not replace them", async () => {
  const browser = new Browser();
  await new Tab(browser).addView("v1");
  browser.missing = true;
  const a = new Tab(browser);
  browser.missing = false;
  assert.match(await a.addView("v2"), /^error: /);
  assert.deepEqual(views(browser), ["v1"]);
});

test("the answer never comes inside the call", () => {
  const browser = new Browser();
  browser.missing = true;
  const a = new Tab(browser);
  a.library.YAFEStorageFlush("YAFE", "OnStorageFlushed");
  assert.deepEqual(a.answers, []);
});

test("nothing changed: no write", async () => {
  const browser = new Browser(), a = new Tab(browser);
  await a.addView("v1");
  const count = browser.transactions;
  assert.equal(await a.flush(), "ok");
  await a.copy();
  assert.equal(browser.transactions, count);
});
