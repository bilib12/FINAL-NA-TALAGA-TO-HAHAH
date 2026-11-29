using UnityEngine;
using UnityEngine.InputSystem;

public class ExampleShipControl : MonoBehaviour
{
    public float acceleration_amount = 1f;
    public float rotation_speed = 1f;
    public GameObject turret;
    public float turret_rotation_speed = 3f;

    private Rigidbody2D shipBody;

    private void Awake()
    {
        shipBody = GetComponent<Rigidbody2D>();
        if (shipBody == null)
        {
            Debug.LogError("ExampleShipControl requires a Rigidbody2D.", this);
            enabled = false;
        }
    }

    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null)
        {
            return;
        }

        float deltaTime = Time.deltaTime;
        bool shift = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;
        if (keyboard.wKey.isPressed)
        {
            shipBody.AddForce((Vector2)transform.up * acceleration_amount * deltaTime);
        }

        if (keyboard.sKey.isPressed)
        {
            shipBody.AddForce(-(Vector2)transform.up * acceleration_amount * deltaTime);
        }

        if (shift && keyboard.aKey.isPressed)
        {
            shipBody.AddForce(-(Vector2)transform.right * acceleration_amount * 0.6f * deltaTime);
        }

        if (shift && keyboard.dKey.isPressed)
        {
            shipBody.AddForce((Vector2)transform.right * acceleration_amount * 0.6f * deltaTime);
        }

        if (!shift && keyboard.dKey.isPressed)
        {
            shipBody.AddTorque(-rotation_speed * deltaTime);
        }

        if (!shift && keyboard.aKey.isPressed)
        {
            shipBody.AddTorque(rotation_speed * deltaTime);
        }

        if (keyboard.cKey.isPressed)
        {
            shipBody.angularVelocity = Mathf.Lerp(shipBody.angularVelocity, 0f, rotation_speed * 0.06f * deltaTime);
            shipBody.linearVelocity = Vector2.Lerp(shipBody.linearVelocity, Vector2.zero, acceleration_amount * 0.06f * deltaTime);
        }

        if (keyboard.hKey.wasPressedThisFrame)
        {
            shipBody.position = Vector2.zero;
            shipBody.linearVelocity = Vector2.zero;
            shipBody.angularVelocity = 0f;
        }
    }
}
