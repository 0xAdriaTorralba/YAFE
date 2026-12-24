# Languages

The interface is in English, Catalan and Spanish (local issue 24).

## For the user

- The app starts in the first language of the device, or of the browser, that it has. If it has none, it starts in English.
  On a computer (the Mac and Windows apps) only the first language of the system counts.
- **Settings** (the gear button; on phones: More, Settings) has the choice: device language, Català, Español, English.
  The change is immediate and stays on the device. The open panel stays open.
- The names of saved views and palettes are the words of the user: they do not change with the language.
- Decimals have a point in all languages, because the value fields read a point. Groups of three digits have a comma in
  English and a space in Catalan and Spanish.

## In the code

`Assets/YAFE/Localization/` (assembly `YAFE.Localization`, no other references):

- `Loc.T("Export image")` gives the text in the language in use. The key is the English text.
- `Loc.T("Saved '{0}'.", name)` fills the values. `Loc.Count(n, one, many)` picks the singular or the plural.
- `"Light|fog"`: the word after the bar is a context and is never shown. It separates two texts that are the same word in
  English only.
- `LocTable` has one row for each key: English, Catalan, Spanish.
- The controls (`TkControls`) translate the label they get. `Tk.Text`, `SetLabel` and `SetValue` take the final text.
- Row ids, element names (`Tk ...`), links, saved values and log lines for the checks stay in English.
- `Loc.Changed`: the shell builds its controls again.

Two texts are outside the table, because they show before the app or outside it: the loading screen
(`WebGLTemplates/YAFE/index.html`) and the Photos permission of iOS (`IOSPostProcess.PhotosTexts`).

## A new text

1. Write `Loc.T("The English text")` in the code, or give the English label to a control.
2. Add its row to `LocTable`.

A new language needs a value in `Language`, its code and name in `Loc`, a column in `LocTable`, the text of the loading
screen and the one of iOS.

## Style

- Catalan and Spanish say "tu" and "tú". Buttons: imperative in Catalan ("Desa"), infinitive in Spanish ("Guardar").
- Names of fractals stay as they are: Burning Ship, Tricorn, Phoenix, Celtic, Mandelbulb, Buddhabrot.
- Quotes: «» in Catalan and Spanish.

## Tests

- `LocTests` (EditMode): each key has a text in each language with the same values; each key of the code is in the table and
  each row has a use; the font has all the characters.
- `EveryTextFits` (PlayMode): all panels of the three pages in the three languages, on six screen sizes (320 to 1280 pt). A
  text that is wider than its label, higher than its label or outside its control fails the test. The density is fixed at 2x.
- `EveryTextFitsAtEachDensity` (PlayMode): the same for the page Gpu2D at nine densities (1x to 3x). The edges of a label are on
  whole pixels, so the place where a line breaks can change with the density of the display.
- `EveryTextIsLocalised` (PlayMode): with `Loc.Pseudo` each text of the table gets marks; a text without marks fails.
- A test run is in English on every computer (`Tests/Shared/EnglishTestRun`).
