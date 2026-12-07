// Files and text entry of the colour palette editor in the WebGL build. C# side: Assets/YAFE/UI/Palettes/PaletteFiles.cs.
//
// Import: a browser opens a file dialog only inside a user gesture, and Unity runs its UI handlers later, in its own
// frame. So the Import button arms the dialog on pointer-down (YAFE_Palette_ArmPick) and the next DOM click or
// touchend opens it inside the gesture. If that event came before Unity saw the pointer-down,
// YAFE_Palette_PickIfPending (Unity's click handler) opens it instead; browsers accept that for a short time after
// a gesture. The text of the file goes to gameObject.method as "F<file name>\n<text>", an error as "E<message>".
//
// Export: a download of a text file from a Blob.
// Text entry: Unity 2021 text fields get no on-screen keyboard in a mobile browser, so the editor asks for names and
// colour codes with window.prompt on devices with a coarse pointer.
var YAFEPaletteFilesLib = {

  $YAFEPF: {
    pending: null,
    input: null,
    maxBytes: 2097152,

    open: function () {
      var job = YAFEPF.pending;
      YAFEPF.pending = null;
      if (!job) return;
      var input = YAFEPF.input;
      if (!input) {
        input = document.createElement("input");
        input.type = "file";
        input.accept = ".json,.map,.ugr,.upr,.txt,application/json,text/plain";
        input.style.display = "none";
        document.body.appendChild(input);
        YAFEPF.input = input;
      }
      input.value = "";
      input.onchange = function () {
        var file = input.files && input.files[0];
        if (!file) return;
        if (file.size > YAFEPF.maxBytes) {
          SendMessage(job.target, job.method, "EThe file is too large (limit 2 MB).");
          return;
        }
        var reader = new FileReader();
        reader.onload = function () { SendMessage(job.target, job.method, "F" + file.name + "\n" + reader.result); };
        reader.onerror = function () { SendMessage(job.target, job.method, "EThe browser could not read the file."); };
        reader.readAsText(file);
      };
      try {
        input.click();
      } catch (e) {
        SendMessage(job.target, job.method, "EThe browser did not open the file dialog.");
      }
    },

    onGesture: function () {
      window.removeEventListener("click", YAFEPF.onGesture, true);
      window.removeEventListener("touchend", YAFEPF.onGesture, true);
      YAFEPF.open();
    }
  },

  // Arms the file dialog for the next click or touchend.
  YAFE_Palette_ArmPick: function (objectPtr, methodPtr) {
    YAFEPF.pending = { target: UTF8ToString(objectPtr), method: UTF8ToString(methodPtr) };
    window.removeEventListener("click", YAFEPF.onGesture, true);
    window.removeEventListener("touchend", YAFEPF.onGesture, true);
    window.addEventListener("click", YAFEPF.onGesture, true);
    window.addEventListener("touchend", YAFEPF.onGesture, true);
  },

  // Opens an armed file dialog that no DOM event has opened yet.
  YAFE_Palette_PickIfPending: function () {
    if (!YAFEPF.pending) return;
    window.removeEventListener("click", YAFEPF.onGesture, true);
    window.removeEventListener("touchend", YAFEPF.onGesture, true);
    YAFEPF.open();
  },

  // Starts the download of a text file. Returns 1 when the download was started, 0 when the browser refused it.
  YAFE_Palette_Download: function (fileNamePtr, textPtr) {
    try {
      var blob = new Blob([UTF8ToString(textPtr)], { type: "application/json" });
      var url = URL.createObjectURL(blob);
      var a = document.createElement("a");
      a.href = url;
      a.download = UTF8ToString(fileNamePtr);
      a.style.display = "none";
      document.body.appendChild(a);
      a.click();
      document.body.removeChild(a);
      setTimeout(function () { URL.revokeObjectURL(url); }, 120000);
      return 1;
    } catch (e) {
      console.warn("[YAFE-Palettes] download failed: " + e);
      return 0;
    }
  },

  // Asks for one line of text. Returns a malloc'd UTF-8 string (the C# marshaller frees it), or 0 when the user
  // cancelled the dialog.
  YAFE_Palette_Prompt: function (messagePtr, valuePtr) {
    var answer = null;
    try { answer = window.prompt(UTF8ToString(messagePtr), UTF8ToString(valuePtr)); } catch (e) {}
    if (answer === null || answer === undefined) return 0;
    var size = lengthBytesUTF8(answer) + 1;
    var ptr = _malloc(size);
    stringToUTF8(answer, ptr, size);
    return ptr;
  },

  // 1 when the main pointer of the device is coarse (a finger).
  YAFE_Palette_CoarsePointer: function () {
    return window.matchMedia && window.matchMedia("(pointer: coarse)").matches ? 1 : 0;
  },

  // Device pixels for one CSS pixel (the browser check converts Unity screen points to page points with it).
  YAFE_Palette_PixelRatio: function () {
    return window.devicePixelRatio || 1;
  }
};

autoAddDeps(YAFEPaletteFilesLib, '$YAFEPF');
mergeInto(LibraryManager.library, YAFEPaletteFilesLib);
