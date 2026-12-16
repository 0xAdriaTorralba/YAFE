using System;
using System.Collections.Generic;
using System.Linq;

namespace YAFE.UI {

    // The values of the page parameters, without Unity objects. One object holds one parameter: the option rows, the
    // shared links, the saved settings and the fractals read it and follow its Changed event.
    // Changed comes only for a new value, so a listener that sets the same value again does not loop.

    /// <summary>A choice from a list of names (family, algorithm, colormap, file format, ...).</summary>
    public sealed class ChoiceParameter {

        readonly List<string> names;

        public event Action Changed;

        public ChoiceParameter(params string[] names) : this(0, names) { }

        public ChoiceParameter(int index, string[] names) {
            this.names = new List<string>(names);
            Index = index;
        }

        public int Index { get; private set; }

        public IReadOnlyList<string> Names { get { return names; } }

        /// The name of the choice; null while the list is empty.
        public string Selected { get { return Index < names.Count ? names[Index] : null; } }

        /// Replaces the list and selects a name (the first one when the list does not have it), without Changed.
        public void SetNames(IEnumerable<string> newNames, string selected) {
            var list = newNames.ToList();
            names.Clear();
            names.AddRange(list);
            SelectSilently(selected);
        }

        /// Shows another choice without Changed: the owner of the parameter corrects a choice it refused.
        public void SelectSilently(string name) {
            Index = Math.Max(0, names.IndexOf(name));
        }

        public void Select(int index) {
            index = Math.Max(0, Math.Min(names.Count - 1, index));
            if (index == Index) return;
            Index = index;
            Announce();
        }

        /// False when the list does not have the name; the choice stays.
        public bool Select(string name) {
            int index = names.IndexOf(name);
            if (index < 0) return false;
            Select(index);
            return true;
        }

        /// Sends Changed for the current choice, after SetNames gave it another meaning.
        public void Announce() {
            Changed?.Invoke();
        }
    }

    /// <summary>A whole number in a range (iterations, threshold, degree, ...).</summary>
    public sealed class NumberParameter {

        /// The value changed; during a drag of its slider this comes for every step.
        public event Action<int> Changed;
        /// The user released the slider (or sent the typed value).
        public event Action Released;

        public NumberParameter(int min, int max, int value) {
            SetRange(min, max, value);
        }

        public int Min { get; private set; }
        public int Max { get; private set; }
        public int Value { get; private set; }

        /// Sets the range and the value without Changed.
        public void SetRange(int min, int max, int value) {
            Min = min;
            Max = max;
            Value = Clamp(value);
        }

        /// True when the value changed. A value outside the range becomes the nearest limit.
        public bool Set(int value) {
            value = Clamp(value);
            if (value == Value) return false;
            Value = value;
            Changed?.Invoke(value);
            return true;
        }

        public void Release() {
            Released?.Invoke();
        }

        int Clamp(int value) {
            return Math.Max(Min, Math.Min(Max, value));
        }
    }

    /// <summary>A switch. One that is not available keeps its value (multi-thread without Web Workers).</summary>
    public sealed class SwitchParameter {

        public event Action<bool> Changed;

        public SwitchParameter(bool on) {
            Reset(on, true);
        }

        public bool On { get; private set; }
        public bool Available { get; private set; }

        /// Sets the state without Changed.
        public void Reset(bool on, bool available) {
            On = on;
            Available = available;
        }

        public void Set(bool on) {
            if (!Available || on == On) return;
            On = on;
            Changed?.Invoke(on);
        }
    }
}
