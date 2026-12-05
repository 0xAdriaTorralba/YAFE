using UnityEngine;

namespace YAFE.Input {

    // Pointer, touch and wheel input read by the gesture components. The default reads UnityEngine.Input;
    // PlayMode tests set Current to a subclass to inject touches and wheel steps.
    public class GestureInputSource {

        static readonly GestureInputSource Default = new GestureInputSource();
        static GestureInputSource current;

        public static GestureInputSource Current {
            get { return current ?? Default; }
            set { current = value; }
        }

        public virtual int TouchCount { get { return UnityEngine.Input.touchCount; } }
        public virtual Touch GetTouch(int index) { return UnityEngine.Input.GetTouch(index); }
        public virtual bool MousePresent { get { return UnityEngine.Input.mousePresent; } }
        public virtual Vector2 MousePosition { get { return UnityEngine.Input.mousePosition; } }
        public virtual Vector2 MouseScrollDelta { get { return UnityEngine.Input.mouseScrollDelta; } }
        public virtual bool GetMouseButtonDown(int button) { return UnityEngine.Input.GetMouseButtonDown(button); }
        public virtual bool GetMouseButton(int button) { return UnityEngine.Input.GetMouseButton(button); }
    }
}
