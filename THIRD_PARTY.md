# Third-party binaries

The compiled libraries and the fonts that are in this repository. `Scripts/check_repo.py` fails when one of them changes, when
a new one is not in this list, or when a file of this list is not there.

"Same as the origin" says if the file here has the same content as the file at the origin. The files were compared on
23 December 2026, by their git blob hash.

| File | Part of | Version | Origin | Same as the origin | SHA-256 |
|------|---------|---------|--------|--------------------|---------|
| `Assets/StandaloneFileBrowser/Plugins/System.Windows.Forms.dll` | StandaloneFileBrowser (Windows) | 1.2 | [gkngkc/UnityStandaloneFileBrowser, tag 1.2](https://github.com/gkngkc/UnityStandaloneFileBrowser/tree/1.2) | Yes. See note 1. | `90b524d667b6d0b919801b80f11e64760480f8f68ac3d9abe797c26a57fc19a3` |
| `Assets/StandaloneFileBrowser/Plugins/Ookii.Dialogs.dll` | StandaloneFileBrowser (Windows) | 1.2 | [gkngkc/UnityStandaloneFileBrowser, tag 1.2](https://github.com/gkngkc/UnityStandaloneFileBrowser/tree/1.2) | Yes. See note 1. | `5c8805ddf818a2c0a3a44a235e904a9896bd6aa8ede4d5ff386ccf945f808df7` |
| `Assets/StandaloneFileBrowser/Plugins/Linux/x86_64/libStandaloneFileBrowser.so` | StandaloneFileBrowser (Linux) | 1.2 | [gkngkc/UnityStandaloneFileBrowser, tag 1.2](https://github.com/gkngkc/UnityStandaloneFileBrowser/tree/1.2) | Yes | `887278b284c79131dd6fbfd940257d79a43dc6d0af9a57556ad3a43e9f773d36` |
| `Assets/StandaloneFileBrowser/Plugins/StandaloneFileBrowser.bundle/Contents/MacOS/StandaloneFileBrowser` | StandaloneFileBrowser (macOS) | 1.2 | [gkngkc/UnityStandaloneFileBrowser, tag 1.2](https://github.com/gkngkc/UnityStandaloneFileBrowser/tree/1.2) | Yes | `27e31ad8013a220fa69a393cbf08fc524ed6565c35cc574b809187871a048af3` |
| `Assets/Plugins/NativeGallery/Android/NativeGallery.aar` | NativeGallery (Android) | 1.9.5 | [yasirkula/UnityNativeGallery, tag v1.9.5](https://github.com/yasirkula/UnityNativeGallery/tree/v1.9.5) | Yes | `7a84c7b539eb0833b7d9a511a719b59955617d8d189ea78e22b6fff04bae6342` |
| `Assets/Fonts/Ubuntu-Regular.ttf` | Ubuntu font | 0.83, from the font itself | Not verified | No. See note 2. | `bac6461feb3488e5d330e7e9434fc8e0c513aa3c1e7b57598eab1654e1055a14` |
| `Assets/Fonts/Ubuntu-Medium.ttf` | Ubuntu font | 0.83, from the font itself | Not verified | No. See note 2. | `05b46df5f30164c74e96343bfe061276a62a10741b9194f7a734cbcf4d9b1c5b` |

Notes:

1. StandaloneFileBrowser brings two libraries of other projects. The version data in the files says Mono, 2.0.50727.1433
   (`System.Windows.Forms.dll`) and Ookii.org, 1.0.0.0 (`Ookii.Dialogs.dll`). Where the author of StandaloneFileBrowser took
   them from is not verified.
2. The files came with a commit of 2020 without a note about their origin. They are not the files of the
   [official 0.83 package](https://assets.ubuntu.com/v1/0cef8205-ubuntu-font-family-0.83.zip) or of the three versions in
   [google/fonts](https://github.com/google/fonts/tree/main/ufl/ubuntu): they are smaller. Most of their tables are different
   from the ones in the official package (for example, they have no `kern` and no `DSIG` table). Who made this version is not
   known. The licence is in `Assets/Fonts/UFL.txt`.

## Change or add a binary

1. Take the file from a release or a tag of its project.
2. Compare it with the origin. For a file in a GitHub repository, `git hash-object <file>` must give the blob hash of the
   file at the tag.
3. Write the row: file, version, origin and `shasum -a 256 <file>`. When you cannot check the origin, write "Not verified".
4. Run `python3 -I Scripts/check_repo.py`.
