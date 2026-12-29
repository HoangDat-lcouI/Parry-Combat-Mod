using System.Collections.Generic;
using UnityEngine;

public class Attack : MonoBehaviour
{
	[SerializeField] private AttackConfigSO _attackConfigSO;
	[SerializeField] private bool _ignoreTargetsAlreadyGettingHit = false;

	private readonly HashSet<Damageable> _hitTargets = new HashSet<Damageable>();
	private Damageable _ownerDamageable;

	public AttackConfigSO AttackConfig => _attackConfigSO;

	private void Awake()
	{
		_ownerDamageable = GetComponentInParent<Damageable>();
		gameObject.SetActive(false);
	}

	private void OnEnable()
	{
		_hitTargets.Clear();
	}

	private void OnDisable()
	{
		_hitTargets.Clear();
	}

	private void OnTriggerEnter(Collider other)
	{
		// Staggered attackers cannot land hits.
		if (_ownerDamageable != null && _ownerDamageable.IsStaggered)
			return;

		// Avoid friendly fire!
		if (other.CompareTag(gameObject.tag))
			return;

		if (!other.TryGetComponent(out Damageable damageableComp) || damageableComp.IsDead)
			return;

		if (_ignoreTargetsAlreadyGettingHit && damageableComp.GetHit)
			return;

		// Each swing can hit each target at most once.
		if (_hitTargets.Add(damageableComp))
			damageableComp.ReceiveAnAttack(_attackConfigSO.AttackStrength, _ownerDamageable != null ? _ownerDamageable.gameObject : transform.root.gameObject);
	}
}
