// Shared-view links for the WebGL build: read and replace the URL hash, listen for a pasted link, and share or
// copy the link. C# side: Assets/YAFE/UI/Core/ViewLinkBridge.cs.
//
// Browsers only allow navigator.share and the clipboard inside a user gesture, and Unity runs its UI handlers
// later, in its own frame. So the Share button arms the share on pointer-down (YAFE_Link_ArmShare) and the next
// DOM click or touchend runs it inside the gesture. If that event came before Unity saw the pointer-down,
// YAFE_Link_ShareIfPending (Unity's click handler) runs it instead; most browsers still accept it then.
var YAFEShareLib = {

  $YAFES: {
    pending: null,

    url: function (hash) {
      return window.location.origin + window.location.pathname + window.location.search + (hash ? "#" + hash : "");
    },

    run: function () {
      var job = YAFES.pending;
      YAFES.pending = null;
      if (!job) return;
      function report(result) { SendMessage(job.target, job.method, result); }
      function ask() {
        // index.html has the text in each language; the app keeps "lang" of the page up to date.
        var texts = (window.yafeTexts || {})[document.documentElement.lang];
        try { window.prompt(texts ? texts.copy : "Copy this link:", job.url); } catch (e) {}
        report("prompt");
      }
      function copy() {
        if (navigator.clipboard && navigator.clipboard.writeText && window.isSecureContext) {
          navigator.clipboard.writeText(job.url).then(function () { report("copied"); }, ask);
        } else {
          ask();
        }
      }
      var touch = window.matchMedia && window.matchMedia("(pointer: coarse)").matches;
      if (touch && navigator.share) {
        navigator.share({ title: document.title, url: job.url }).then(function () { report("shared"); }, function (e) {
          if (e && e.name === "AbortError") report("cancelled"); else copy();
        });
      } else {
        copy();
      }
    },

    onGesture: function () {
      window.removeEventListener("click", YAFES.onGesture, true);
      window.removeEventListener("touchend", YAFES.onGesture, true);
      YAFES.run();
    }
  },

  // Current hash without '#', as a malloc'd UTF-8 string (the C# marshaller frees it).
  YAFE_Link_GetHash: function () {
    var h = (window.location.hash || "").replace(/^#/, "");
    var size = lengthBytesUTF8(h) + 1;
    var ptr = _malloc(size);
    stringToUTF8(h, ptr, size);
    return ptr;
  },

  // Replaces the hash without a new history entry and without a hashchange event.
  YAFE_Link_ReplaceHash: function (hashPtr) {
    var h = UTF8ToString(hashPtr);
    try {
      window.history.replaceState(window.history.state, "",
        window.location.pathname + window.location.search + (h ? "#" + h : ""));
    } catch (e) {
      console.warn("[YAFE] could not update the URL hash: " + e);
    }
  },

  // Calls gameObject.method(hash) when the user edits or pastes a link in the address bar of the open page.
  YAFE_Link_ListenHashChange: function (objectPtr, methodPtr) {
    var target = UTF8ToString(objectPtr);
    var method = UTF8ToString(methodPtr);
    window.addEventListener("hashchange", function () {
      SendMessage(target, method, (window.location.hash || "").replace(/^#/, ""));
    });
  },

  // Arms a share of the page URL with this hash for the next click or touchend. The result ("shared", "copied",
  // "prompt" or "cancelled") goes to gameObject.method.
  YAFE_Link_ArmShare: function (hashPtr, objectPtr, methodPtr) {
    YAFES.pending = { url: YAFES.url(UTF8ToString(hashPtr)), target: UTF8ToString(objectPtr), method: UTF8ToString(methodPtr) };
    window.removeEventListener("click", YAFES.onGesture, true);
    window.removeEventListener("touchend", YAFES.onGesture, true);
    window.addEventListener("click", YAFES.onGesture, true);
    window.addEventListener("touchend", YAFES.onGesture, true);
  },

  // Runs an armed share that no DOM event has run yet.
  YAFE_Link_ShareIfPending: function () {
    if (!YAFES.pending) return;
    window.removeEventListener("click", YAFES.onGesture, true);
    window.removeEventListener("touchend", YAFES.onGesture, true);
    YAFES.run();
  }
};

autoAddDeps(YAFEShareLib, '$YAFES');
mergeInto(LibraryManager.library, YAFEShareLib);
