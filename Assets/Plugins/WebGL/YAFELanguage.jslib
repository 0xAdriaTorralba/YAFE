// The language of the page (Assets/YAFE/Localization/Loc.cs).
var YAFELanguageLib = {

  // The languages of the browser, the preferred one first: "ca-ES,es,en".
  YAFE_Lang_Browser: function () {
    var list = "";
    try {
      list = (navigator.languages && navigator.languages.length ? navigator.languages : [navigator.language || ""]).join(",");
    } catch (e) {}
    var size = lengthBytesUTF8(list) + 1;
    var buffer = _malloc(size);
    stringToUTF8(list, buffer, size);
    return buffer;
  },

  // code: the language in use ("en", "ca", "es"). choice: the pick of the user, or "" for the language of the system.
  // index.html reads the choice for its loading screen.
  YAFE_Lang_Set: function (code, choice) {
    try { document.documentElement.lang = UTF8ToString(code); } catch (e) {}
    try {
      var c = UTF8ToString(choice);
      if (c) window.localStorage.setItem("yafe.language", c); else window.localStorage.removeItem("yafe.language");
    } catch (e) {}
  }
};
mergeInto(LibraryManager.library, YAFELanguageLib);
