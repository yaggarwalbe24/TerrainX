using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>Free-flying camera: hold the right mouse button to look, WASD/QE to move.</summary>
public class FlyCamera : MonoBehaviour
{
    public float speed = 2f;
    public float lookSensitivity = 0.12f;

    Vector3 startPosition;
    Quaternion startRotation;

    void Start()
    {
        startPosition = transform.position;
        startRotation = transform.rotation;
    }

    void Update()
    {
        var keys = Keyboard.current;
        var mouse = Mouse.current;
        if (keys == null || mouse == null) return;

        if (keys.fKey.wasPressedThisFrame) transform.SetPositionAndRotation(startPosition, startRotation);

        if (mouse.rightButton.isPressed)
        {
            Vector2 delta = mouse.delta.ReadValue() * lookSensitivity;
            Vector3 angles = transform.eulerAngles;
            float pitch = Mathf.Clamp(Mathf.DeltaAngle(0f, angles.x) - delta.y, -89f, 89f);
            transform.rotation = Quaternion.Euler(pitch, angles.y + delta.x, 0f);
        }

        var move = new Vector3(
            Axis(keys.dKey.isPressed, keys.aKey.isPressed),
            Axis(keys.eKey.isPressed, keys.qKey.isPressed),
            Axis(keys.wKey.isPressed, keys.sKey.isPressed));
        float rate = speed * (keys.shiftKey.isPressed ? 3f : 1f);
        transform.position += (transform.right * move.x + Vector3.up * move.y + transform.forward * move.z) * (rate * Time.unscaledDeltaTime);
    }

    static float Axis(bool positive, bool negative) => (positive ? 1f : 0f) - (negative ? 1f : 0f);
}
