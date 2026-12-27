using UnityEngine;
using UnityEngine.InputSystem;

public sealed class VehicleInput : MonoBehaviour
{
    public float Throttle { get; private set; }
    public float Steering { get; private set; }
    public bool Handbrake { get; private set; }
    public bool ResetPressed { get; private set; }
    public bool PausePressed { get; private set; }

    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null)
        {
            Throttle = 0f;
            Steering = 0f;
            Handbrake = false;
            ResetPressed = false;
            PausePressed = false;
            return;
        }

        bool accelerate = keyboard.wKey.isPressed;
        bool reverseOrBrake = keyboard.sKey.isPressed;
        bool steerLeft = keyboard.aKey.isPressed;
        bool steerRight = keyboard.dKey.isPressed;

        Throttle = accelerate ? 1f : reverseOrBrake ? -1f : 0f;
        Steering = steerLeft ? -1f : steerRight ? 1f : 0f;
        Handbrake = keyboard.spaceKey.isPressed;
        ResetPressed = keyboard.rKey.wasPressedThisFrame;
        PausePressed = keyboard.escapeKey.wasPressedThisFrame;
    }
}
