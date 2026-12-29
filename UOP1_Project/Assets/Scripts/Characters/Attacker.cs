using UnityEngine;

public class Attacker : MonoBehaviour
{
	[SerializeField] private GameObject _attackCollider;

	public bool IsWeaponActive => _attackCollider != null && _attackCollider.activeSelf;

	private void Awake()
	{
		DisableWeapon();
	}

	private void OnDisable()
	{
		DisableWeapon();
	}

	public void EnableWeapon()
	{
		if (_attackCollider != null)
			_attackCollider.SetActive(true);
	}

	public void DisableWeapon()
	{
		if (_attackCollider != null)
			_attackCollider.SetActive(false);
	}
}
