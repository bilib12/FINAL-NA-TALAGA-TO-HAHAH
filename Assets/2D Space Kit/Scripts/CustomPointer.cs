using UnityEngine;
using UnityEngine.InputSystem;

[System.Serializable]
public class CustomPointer : MonoBehaviour
{
    public Texture pointerTexture;
    public bool use_mouse_input;
    public bool use_gamepad_input;
    public bool pointer_returns_to_center;
    public bool instant_snapping;
    public float center_speed = 5f;
    public bool invert_y_axis;
    public float deadzone_radius;
    public float thumbstick_speed_modifier = 1f;
    public float mouse_sensitivity_modifier = 15f;

    public static Vector2 pointerPosition;

    [HideInInspector]
    public Rect deadzone_rect;

    public static CustomPointer instance;

    private void Awake()
    {
        pointerPosition = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
        instance = this;
        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;
    }

    private void Start()
    {
        UpdateDeadzone();
        if (!use_mouse_input && !use_gamepad_input)
        {
            Debug.LogError("(FlightControls) No input method selected. Select mouse or gamepad on CustomPointer.", this);
        }
    }

    private void Update()
    {
        UpdateDeadzone();
        if (use_mouse_input && Mouse.current != null)
        {
            Vector2 mousePosition = Mouse.current.position.ReadValue();
            pointerPosition = new Vector2(mousePosition.x, invert_y_axis ? Screen.height - mousePosition.y : mousePosition.y);
        }
        else if (use_gamepad_input && Gamepad.current != null)
        {
            Vector2 stick = Gamepad.current.leftStick.ReadValue();
            if (invert_y_axis)
            {
                stick.y = -stick.y;
            }

            pointerPosition += stick * thumbstick_speed_modifier;
        }

        if (pointer_returns_to_center && !deadzone_rect.Contains(pointerPosition))
        {
            Gamepad gamepad = Gamepad.current;
            bool idle = gamepad == null || gamepad.leftStick.ReadValue().sqrMagnitude < 0.001f;
            if (use_gamepad_input && idle && instant_snapping)
            {
                pointerPosition = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            }
            else
            {
                pointerPosition = Vector2.Lerp(
                    pointerPosition,
                    new Vector2(Screen.width * 0.5f, Screen.height * 0.5f),
                    center_speed * Time.deltaTime);
            }
        }

        pointerPosition.x = Mathf.Clamp(pointerPosition.x, 0f, Screen.width);
        pointerPosition.y = Mathf.Clamp(pointerPosition.y, 0f, Screen.height);
    }

    private void UpdateDeadzone()
    {
        deadzone_rect = new Rect(
            Screen.width * 0.5f - deadzone_radius,
            Screen.height * 0.5f - deadzone_radius,
            deadzone_radius * 2f,
            deadzone_radius * 2f);
    }

    private void OnGUI()
    {
        if (pointerTexture != null)
        {
            GUI.DrawTexture(
                new Rect(
                    pointerPosition.x - pointerTexture.width * 0.5f,
                    Screen.height - pointerPosition.y - pointerTexture.height * 0.5f,
                    pointerTexture.width,
                    pointerTexture.height),
                pointerTexture);
        }
    }

    private void OnDestroy()
    {
        if (instance == this)
        {
            instance = null;
        }
    }
}
