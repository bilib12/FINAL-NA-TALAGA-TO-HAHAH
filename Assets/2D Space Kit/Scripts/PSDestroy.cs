using UnityEngine;
public class PSDestroy : MonoBehaviour
{
	private void Start()
	{
		ParticleSystem particles = GetComponent<ParticleSystem>();
		if (particles == null)
		{
			Debug.LogError("PSDestroy requires a ParticleSystem.", this);
			return;
		}

		Destroy(gameObject, particles.main.duration);
	}
}
