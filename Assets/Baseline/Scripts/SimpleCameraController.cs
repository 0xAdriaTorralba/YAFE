using UnityEngine;


public class SimpleCameraController : MonoBehaviour
{
    class CameraState
    {
        public float yaw;
        public float pitch;
        public float roll;
        public float x;
        public float y;
        public float z;

        public void SetFromTransform(Transform t)
        {
            pitch = t.eulerAngles.x;
            yaw = t.eulerAngles.y;
            roll = t.eulerAngles.z;
            x = t.position.x;
            y = t.position.y;
            z = t.position.z;
        }

        public void Translate(Vector3 translation)
        {
            Vector3 rotatedTranslation = Quaternion.Euler(pitch, yaw, roll) * translation;

            x += rotatedTranslation.x;
            y += rotatedTranslation.y;
            z += rotatedTranslation.z;
        }

        public void LerpTowards(CameraState target, float positionLerpPct, float rotationLerpPct)
        {
            yaw = Mathf.Lerp(yaw, target.yaw, rotationLerpPct);
            pitch = Mathf.Lerp(pitch, target.pitch, rotationLerpPct);
            roll = Mathf.Lerp(roll, target.roll, rotationLerpPct);
            
            x = Mathf.Lerp(x, target.x, positionLerpPct);
            y = Mathf.Lerp(y, target.y, positionLerpPct);
            z = Mathf.Lerp(z, target.z, positionLerpPct);
        }

        public void UpdateTransform(Transform t)
        {
            t.eulerAngles = new Vector3(pitch, yaw, roll);
            t.position = new Vector3(x, y, z);
        }

    }
    
    CameraState m_TargetCameraState = new CameraState();
    bool m_RightDragOnView;   // the right button went down over the 3D view (not over the shell)
    CameraState m_InterpolatingCameraState = new CameraState();

    [Header("Movement Settings")]
    [Tooltip("Exponential boost factor on translation, controllable by mouse wheel.")]
    public float boost = 3.5f;

    [Tooltip("Time it takes to interpolate camera position 99% of the way to the target."), Range(0.001f, 1f)]
    public float positionLerpTime = 0.2f;

    [Header("Rotation Settings")]
    [Tooltip("X = Change in mouse position.\nY = Multiplicative factor for camera rotation.")]
    public AnimationCurve mouseSensitivityCurve = new AnimationCurve(new Keyframe(0f, 0.5f, 0f, 5f), new Keyframe(1f, 2.5f, 0f, 0f));

    [Tooltip("Time it takes to interpolate camera rotation 99% of the way to the target."), Range(0.001f, 1f)]
    public float rotationLerpTime = 0.01f;

    [Tooltip("Whether or not to invert our Y axis for mouse input to rotation.")]
    public bool invertY = false;

    private bool automaticRotation = true;

    void OnEnable()
    {
        m_TargetCameraState.SetFromTransform(transform);
        m_InterpolatingCameraState.SetFromTransform(transform);
        //automaticRotation = true;

    }

    Vector3 GetInputTranslationDirection()
    {
        Vector3 direction = new Vector3();
        if (Input.GetKey(KeyCode.W))
        {
            direction += Vector3.forward;
        }
        if (Input.GetKey(KeyCode.S))
        {
            direction += Vector3.back;
        }
        if (Input.GetKey(KeyCode.A))
        {
            direction += Vector3.left;
        }
        if (Input.GetKey(KeyCode.D))
        {
            direction += Vector3.right;
        }
        if (Input.GetKey(KeyCode.Q))
        {
            direction += Vector3.down;
        }
        if (Input.GetKey(KeyCode.E))
        {
            direction += Vector3.up;
        }
        return direction;
    }
    
    void Update()
    {
        if (automaticRotation){
            m_TargetCameraState.yaw -= Time.deltaTime;
            m_TargetCameraState.Translate(Vector3.right * Time.deltaTime/20.0f);
        }

  

        // Exit Sample. With the UI Toolkit shell, Esc belongs to the shell (close a panel, show the controls): no quit ([43] M4.1).
        if (Input.GetKey(KeyCode.Escape) && !YAFE.UI.Toolkit.ShellPointer.ShellActive)
        {
            Application.Quit();
            #if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false; 
            #endif
        }

        // Hide and lock cursor when right mouse button pressed. A press that starts over a control of the UI Toolkit
        // shell is for the shell: no lock and no rotation until the button is up again ([43] M4).
        if (Input.GetMouseButtonDown(1))
        {
            m_RightDragOnView = !YAFE.UI.Toolkit.ShellPointer.IsOver(Input.mousePosition);
            if (m_RightDragOnView)
            {
                Cursor.lockState = CursorLockMode.Locked;
            }
        }

        // Unlock and show cursor when right mouse button released
        if (Input.GetMouseButtonUp(1))
        {
            m_RightDragOnView = false;
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
        }

        // Rotation
        if (m_RightDragOnView && Input.GetMouseButton(1))
        {
            var mouseMovement = new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y") * (invertY ? 1 : -1));
            
            var mouseSensitivityFactor = mouseSensitivityCurve.Evaluate(mouseMovement.magnitude);

            m_TargetCameraState.yaw += mouseMovement.x * mouseSensitivityFactor;
            m_TargetCameraState.pitch += mouseMovement.y * mouseSensitivityFactor;
        }
        
        // Translation
        var translation = GetInputTranslationDirection() * Time.deltaTime;

        // Speed up movement when shift key held
        if (Input.GetKey(KeyCode.LeftShift))
        {
            translation *= 10.0f;
        }
        
        // Modify movement by a boost factor (defined in Inspector and modified in play mode through the mouse scroll wheel)
        // A wheel over a control of the shell (a scrolling sheet or list) is for the shell ([43] M4.1).
        if (!YAFE.UI.Toolkit.ShellPointer.IsOver(Input.mousePosition))
        {
            boost += Input.mouseScrollDelta.y * 0.2f;
        }
        translation *= Mathf.Pow(2.0f, boost);

        m_TargetCameraState.Translate(translation);

        // Framerate-independent interpolation
        // Calculate the lerp amount, such that we get 99% of the way to our target in the specified time
        var positionLerpPct = 1f - Mathf.Exp((Mathf.Log(1f - 0.99f) / positionLerpTime) * Time.deltaTime);
        var rotationLerpPct = 1f - Mathf.Exp((Mathf.Log(1f - 0.99f) / rotationLerpTime) * Time.deltaTime);
        m_InterpolatingCameraState.LerpTowards(m_TargetCameraState, positionLerpPct, rotationLerpPct);

        m_InterpolatingCameraState.UpdateTransform(transform);
 
    }

    // ---- Touch / programmatic camera control (used by YAFE.Input.OrbitGestureInput) ----

    public const float MaxOrbitPitch = 89f;
    public const float MinDollyDistance = 0.2f, MaxDollyDistance = 20f;

    // The target of the camera (where the interpolation goes), read-only: the touch input tells the orbit and dolly
    // limits from it ([43] M4.1 haptics).
    public float TargetPitch { get { return Mathf.DeltaAngle(0f, m_TargetCameraState.pitch); } }
    public Vector3 TargetPosition { get { return new Vector3(m_TargetCameraState.x, m_TargetCameraState.y, m_TargetCameraState.z); } }

    // Rotates the camera around a pivot: yaw around world up, pitch around the camera right axis.
    public void Orbit(Vector3 pivot, float yawDegrees, float pitchDegrees){
        Quaternion oldRotation = Quaternion.Euler(m_TargetCameraState.pitch, m_TargetCameraState.yaw, m_TargetCameraState.roll);
        m_TargetCameraState.yaw += yawDegrees;
        // Keep the camera from flipping over the poles: pitch stays within +-MaxOrbitPitch.
        float currentPitch = Mathf.DeltaAngle(0f, m_TargetCameraState.pitch);
        pitchDegrees = Mathf.Clamp(currentPitch + pitchDegrees, -MaxOrbitPitch, MaxOrbitPitch) - currentPitch;
        m_TargetCameraState.pitch += pitchDegrees;
        Quaternion newRotation = Quaternion.Euler(m_TargetCameraState.pitch, m_TargetCameraState.yaw, m_TargetCameraState.roll);
        Vector3 position = new Vector3(m_TargetCameraState.x, m_TargetCameraState.y, m_TargetCameraState.z);
        Vector3 offset = newRotation * Quaternion.Inverse(oldRotation) * (position - pivot);
        m_TargetCameraState.x = pivot.x + offset.x;
        m_TargetCameraState.y = pivot.y + offset.y;
        m_TargetCameraState.z = pivot.z + offset.z;
    }

    // Moves towards (factor > 1) or away from (factor < 1) the pivot.
    public void Dolly(Vector3 pivot, float factor){
        if (factor <= 0f) return;
        Vector3 position = new Vector3(m_TargetCameraState.x, m_TargetCameraState.y, m_TargetCameraState.z);
        Vector3 offset = position - pivot;
        float distance = Mathf.Clamp(offset.magnitude / factor, MinDollyDistance, MaxDollyDistance);
        offset = offset.normalized * distance;
        m_TargetCameraState.x = pivot.x + offset.x;
        m_TargetCameraState.y = pivot.y + offset.y;
        m_TargetCameraState.z = pivot.z + offset.z;
    }

    // Turns the camera in its place (the keyboard; the right drag does the same).
    public void Look(float yawDegrees, float pitchDegrees){
        m_TargetCameraState.yaw += yawDegrees;
        float pitch = Mathf.DeltaAngle(0f, m_TargetCameraState.pitch);
        m_TargetCameraState.pitch = Mathf.Clamp(pitch + pitchDegrees, -MaxOrbitPitch, MaxOrbitPitch);
    }

    // Moves in camera space (x right, y up, z forward).
    public void MoveLocal(Vector3 delta){
        m_TargetCameraState.Translate(delta);
    }

    public void ResetTo(Vector3 position, Quaternion rotation){
        transform.position = position;
        transform.rotation = rotation;
        m_TargetCameraState.SetFromTransform(transform);
        m_InterpolatingCameraState.SetFromTransform(transform);
    }

    public bool GetAutomaticRotation(){
        return automaticRotation;
    }

    public void SetAutomaticRotation(bool automaticRotation){
        this.automaticRotation = automaticRotation;
    }
}
