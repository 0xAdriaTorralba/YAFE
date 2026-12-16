using System;
using UnityEngine;

/// The frame rate of a GPU page, smoothed over the last frames. The shell shows it in the read-out.
public class FPSDisplay : MonoBehaviour
{
    private float deltaTime = 0.0f;

    /// Whole frames per second; 0 before the first frame.
    public float FramesPerSecond {
        get { return deltaTime > 0f ? (float)Math.Round(1.0 / deltaTime, MidpointRounding.AwayFromZero) : 0f; }
    }

    void Update()
    {
        deltaTime += (Time.unscaledDeltaTime - deltaTime) * 0.1f;
    }
}
