using UnityEngine;
using UnityEngine.InputSystem;

public class PlayerControlledTurret : MonoBehaviour
{
    public GameObject weapon_prefab;
    public GameObject[] barrel_hardpoints;
    public float turret_rotation_speed = 3f;
    public float shot_speed;

    private int barrel_index;

    private void Update()
    {
        Camera mainCamera = Camera.main;
        if (mainCamera != null)
        {
            Vector2 turretPosition = mainCamera.WorldToScreenPoint(transform.position);
            Vector2 direction = CustomPointer.pointerPosition - turretPosition;
            if (direction.sqrMagnitude > 0.01f)
            {
                float wantedAngle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg - 90f;
                float angle = Mathf.LerpAngle(transform.eulerAngles.z, wantedAngle, turret_rotation_speed * Time.deltaTime);
                transform.rotation = Quaternion.Euler(0f, 0f, angle);
            }
        }

        Mouse mouse = Mouse.current;
        if (mouse == null || !mouse.leftButton.wasPressedThisFrame)
        {
            return;
        }

        if (weapon_prefab == null || barrel_hardpoints == null || barrel_hardpoints.Length == 0 ||
            barrel_hardpoints[barrel_index] == null)
        {
            Debug.LogError("PlayerControlledTurret requires a weapon prefab and valid barrel hardpoints.", this);
            return;
        }

        GameObject bullet = Instantiate(weapon_prefab, barrel_hardpoints[barrel_index].transform.position, transform.rotation);
        Rigidbody2D body = bullet.GetComponent<Rigidbody2D>();
        Projectile projectile = bullet.GetComponent<Projectile>();
        if (body == null || projectile == null)
        {
            Debug.LogError("The turret weapon prefab requires Rigidbody2D and Projectile components.", bullet);
            Destroy(bullet);
            return;
        }

        body.AddForce((Vector2)bullet.transform.up * shot_speed);
        projectile.firing_ship = transform.parent != null ? transform.parent.gameObject : gameObject;
        barrel_index = (barrel_index + 1) % barrel_hardpoints.Length;
    }
}
