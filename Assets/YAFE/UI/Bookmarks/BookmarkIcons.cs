using System;
using UnityEngine;

namespace YAFE.UI {

    // Icons of the bookmark list: the line icons of the interface (LineIconShapes through ProceduralIcons).
    public static class BookmarkIcons {
        public static Sprite Close() { return ProceduralIcons.Get("close"); }
        public static Sprite Pencil() { return ProceduralIcons.Get("pencil"); }
        public static Sprite Trash() { return ProceduralIcons.Get("trash"); }
        public static Sprite Picture() { return ProceduralIcons.Get("picture"); }
    }
}
