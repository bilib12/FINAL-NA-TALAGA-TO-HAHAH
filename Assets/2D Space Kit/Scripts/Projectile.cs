using UnityEngine;
public class Projectile : MonoBehaviour {
	public GameObject shoot_effect;
	public GameObject hit_effect;
	public GameObject firing_ship;
	
	void Start () {
		if (shoot_effect != null) {
			GameObject obj = Instantiate(shoot_effect, transform.position - new Vector3(0, 0, 5), Quaternion.identity);
			if (firing_ship != null) {
				obj.transform.SetParent(firing_ship.transform);
			}
		}

		Destroy(gameObject, 5f);
	}
	
	void OnTriggerEnter2D(Collider2D col) {
		if (col == null || col.GetComponentInParent<Projectile>() != null ||
			(firing_ship != null && (col.transform == firing_ship.transform || col.transform.IsChildOf(firing_ship.transform)))) {
			return;
		}

		if (hit_effect != null) {
			Instantiate(hit_effect, transform.position, Quaternion.identity);
		}

		Destroy(gameObject);
	}
}
