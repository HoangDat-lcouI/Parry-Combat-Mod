using System;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Events;

public class Damageable : MonoBehaviour
{
	[Header("Health")]
	[SerializeField] private HealthConfigSO _healthConfigSO;
	[SerializeField] private HealthSO _currentHealthSO;

	[Header("Combat")]
	[SerializeField] private GetHitEffectConfigSO _getHitEffectSO;
	[SerializeField] private Renderer _mainMeshRenderer;
	[SerializeField] private DroppableRewardConfigSO _droppableRewardSO;

	[Header("Broadcasting On")]
	[SerializeField] private VoidEventChannelSO _updateHealthUI = default;
	[SerializeField] private VoidEventChannelSO _deathEvent = default;

	[Header("Listening To")]
	[SerializeField] private IntEventChannelSO _restoreHealth = default; //Getting cured when eating food

	public DroppableRewardConfigSO DroppableRewardConfig => _droppableRewardSO;

	//Flags that the StateMachine uses for Conditions to move between states
	public bool GetHit { get; set; }
	public bool IsDead { get; set; }
	public bool IsInvulnerable { get; set; }
	public bool IsStaggered => _staggerTimer > 0f;

	// Return true to negate the incoming attack (used by Parry).
	public Func<int, GameObject, bool> OnIncomingAttack;

	public GetHitEffectConfigSO GetHitEffectConfig => _getHitEffectSO;
	public Renderer MainMeshRenderer => _mainMeshRenderer; //used to apply the hit flash effect

	public event UnityAction OnDie;

	private float _staggerTimer;
	private NavMeshAgent _navMeshAgent;
	private bool _pausedAgentForStagger;
	private Attacker _attacker;

	private void Awake()
	{
		_navMeshAgent = GetComponent<NavMeshAgent>();
		_attacker = GetComponent<Attacker>();

		//If the HealthSO hasn't been provided in the Inspector (as it's the case for the player),
		//we create a new SO unique to this instance of the component. This is typical for enemies.
		if (_currentHealthSO == null)
		{
			_currentHealthSO = ScriptableObject.CreateInstance<HealthSO>();
			_currentHealthSO.SetMaxHealth(_healthConfigSO.InitialHealth);
			_currentHealthSO.SetCurrentHealth(_healthConfigSO.InitialHealth);
		}

		if (_updateHealthUI != null)
			_updateHealthUI.RaiseEvent();
	}

	private void Update()
	{
		if (_staggerTimer > 0f)
		{
			_staggerTimer -= Time.deltaTime;
			if (_staggerTimer <= 0f)
			{
				_staggerTimer = 0f;
				if (_pausedAgentForStagger && _navMeshAgent != null && _navMeshAgent.isActiveAndEnabled && _navMeshAgent.isOnNavMesh)
				{
					_navMeshAgent.isStopped = false;
				}
				_pausedAgentForStagger = false;
			}
		}
	}

	private void OnEnable()
	{
		if(_restoreHealth != null)
			_restoreHealth.OnEventRaised += Cure;
	}

	private void OnDisable()
	{
		if(_restoreHealth != null)
			_restoreHealth.OnEventRaised -= Cure;
	}

	public void ReceiveAnAttack(int damage)
	{
		ReceiveAnAttack(damage, null);
	}

	public void ReceiveAnAttack(int damage, GameObject attacker)
	{
		if (IsDead || IsInvulnerable)
			return;

		if (OnIncomingAttack != null && OnIncomingAttack.Invoke(damage, attacker))
			return;

		_currentHealthSO.InflictDamage(damage);

		if (_updateHealthUI != null)
			_updateHealthUI.RaiseEvent();

		GetHit = true;

		if (_currentHealthSO.CurrentHealth <= 0)
		{
			IsDead = true;

			if (OnDie != null)
				OnDie.Invoke();

			if (_deathEvent != null)
				_deathEvent.RaiseEvent();

			_currentHealthSO.SetCurrentHealth(_healthConfigSO.InitialHealth);
		}
	}

	public void ApplyStagger(float duration)
	{
		if (IsDead || duration <= 0f)
			return;

		_staggerTimer = Mathf.Max(_staggerTimer, duration);
		GetHit = true;

		if (_attacker != null)
			_attacker.DisableWeapon();

		if (_navMeshAgent != null && _navMeshAgent.isActiveAndEnabled && _navMeshAgent.isOnNavMesh)
		{
			_navMeshAgent.isStopped = true;
			_pausedAgentForStagger = true;
		}
	}

	public void Kill()
	{
		ReceiveAnAttack(_currentHealthSO.CurrentHealth);
	}

	/// <summary>
	/// Called by the StateMachine action ResetHealthSO. Used to revive the Rock critters.
	/// </summary>
	public void Revive()
	{
		_currentHealthSO.SetCurrentHealth(_healthConfigSO.InitialHealth);
		
		if (_updateHealthUI != null)
			_updateHealthUI.RaiseEvent();
			
		IsDead = false;
	}

	/// <summary>
	/// Used for cure events, like eating food. Triggered by an IntEventChannelSO.
	/// </summary>
	private void Cure(int healthToAdd)
	{
		if (IsDead)
			return;
			
		_currentHealthSO.RestoreHealth(healthToAdd);

		if (_updateHealthUI != null)
			_updateHealthUI.RaiseEvent();
	}
}
