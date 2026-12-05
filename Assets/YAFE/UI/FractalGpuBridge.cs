using System;
using System.Reflection;
using UnityEngine;

namespace YAFE.UI {
    // Binds the 2D GPU fractal API at run time so the same UI code works with the float API on
    // master and with the double-precision API of the GPU branch (yafe/shaders-fractals):
    //   FractalGPU.UpdateZoom(double), FractalGPU.UpdatePosition(double, double), JuliaGPU.GetSeed().
    // When the double overloads exist they are used directly; otherwise the values are cast to float.
    public static class FractalGpuBridge {
        const BindingFlags Flags = BindingFlags.Public | BindingFlags.Instance;

        public static bool HasDoubleApi(FractalGPU fractal) {
            return fractal != null && fractal.GetType().GetMethod("UpdateZoom", Flags, null, new[] { typeof(double) }, null) != null;
        }

        public static Action<double> ZoomSetter(FractalGPU fractal) {
            var mi = fractal.GetType().GetMethod("UpdateZoom", Flags, null, new[] { typeof(double) }, null);
            if (mi != null) return (Action<double>)Delegate.CreateDelegate(typeof(Action<double>), fractal, mi);
            return z => fractal.UpdateZoom((float)z);
        }

        public static Action<double, double> PositionSetter(FractalGPU fractal) {
            var mi = fractal.GetType().GetMethod("UpdatePosition", Flags, null, new[] { typeof(double), typeof(double) }, null);
            if (mi != null) return (Action<double, double>)Delegate.CreateDelegate(typeof(Action<double, double>), fractal, mi);
            return (x, y) => fractal.UpdatePosition((float)x, (float)y);
        }

        // Current Julia constant, or null when this JuliaGPU has no GetSeed() (master).
        public static Func<Vector2> SeedGetter(JuliaGPU julia) {
            if (julia == null) return null;
            var mi = julia.GetType().GetMethod("GetSeed", Flags, null, Type.EmptyTypes, null);
            if (mi == null || mi.ReturnType != typeof(Vector2)) return null;
            return (Func<Vector2>)Delegate.CreateDelegate(typeof(Func<Vector2>), julia, mi);
        }
    }
}
