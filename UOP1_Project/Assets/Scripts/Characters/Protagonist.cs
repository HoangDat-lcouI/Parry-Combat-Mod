using System;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// <para>This component consumes input on the InputReader and stores its values. The input is then read, and manipulated, by the StateMachines's Actions.</para>
/// </summary>
public class Protagonist : MonoBehaviour
{
	[SerializeField] private InputReader _inputReader = default;
	[SerializeField] private TransformAnchor _gameplayCameraTransform = default;

	[Header("Combat - Swing Combo")]
	[SerializeField] private int _maxComboHits = 2;
	[SerializeField] private float _attackBufferDuration = 0.25f;
	[SerializeField] private float _comboCooldownAfterFinalHit = 0.35f;

	[Header("Combat - Lock On")]
	[SerializeField] private float _lockOnRange = 12f;
	[SerializeField] private float _lockOnBreakRange = 14f;
	[SerializeField] private float _lockOnTurnSpeed = 14f;
	[SerializeField] private float _lockOnScreenCenterWeight = 1f;

	[Header("Combat - Dodge")]
	[SerializeField] private float _dodgeSpeed = 11f;
	[SerializeField] private float _dodgeDuration = 0.3f;
	[SerializeField] private float _dodgeInvulnerabilityDuration = 0.3f;
	[SerializeField] private float _dodgeCooldown = 0.6f;
	[SerializeField] private Transform _visualRoot = default;

	[Header("Combat - Parry")]
	[SerializeField] private float _parryWindow = 0.2f;
	[SerializeField] private float _parryRecoveryDuration = 0.45f;
	[SerializeField] private float _parryStaggerDuration = 1f;
	[SerializeField] private float _parryCooldown = 0.25f;
	[SerializeField] private float _parryLeanAngle = -18f;

	private static readonly int s_caneHitHash = Animator.StringToHash("CaneHit");
	private static readonly int s_caneHit2Hash = Animator.StringToHash("CaneHit2");
	private static readonly int s_jumpStateHash = Animator.StringToHash("Jump");
	private static readonly int s_landStateHash = Animator.StringToHash("Land");
	private static readonly int s_movingSpeedHash = Animator.StringToHash("MovingSpeed");

	private Animator _animator;
	private Attacker _attacker;
	private CharacterController _characterController;
	private Damageable _damageable;
	private Quaternion _defaultVisualLocalRotation = Quaternion.identity;
	private bool _visualModified;
	private Vector2 _inputVector;
	private float _previousSpeed;
	private float _attackBufferTimer;
	private float _comboCooldownTimer;
	private int _comboStep;
	private bool _wasInAttackAnimation;

	// Lock-on state
	public Damageable LockOnTarget { get; private set; }
	public bool IsLockedOn => LockOnTarget != null;
	public event Action<Transform> LockOnTargetChanged;

	// Dodge state
	private float _dodgeTimer;
	private float _dodgeCooldownTimer;
	private float _invulnerabilityTimer;
	private Vector3 _dodgeDirection;
	public bool IsDodging => _dodgeTimer > 0f;

	// Parry state
	private float _parryWindowTimer;
	private float _parryRecoveryTimer;
	private float _parryCooldownTimer;
	private bool _parrySucceeded;
	public bool IsParrying => _parryWindowTimer > 0f;
	public bool IsInParryRecovery => _parryRecoveryTimer > 0f;

	//These fields are read and manipulated by the StateMachine actions
	[NonSerialized] public bool jumpInput;
	[NonSerialized] public bool extraActionInput;
	[NonSerialized] public bool attackInput;
	[NonSerialized] public Vector3 movementInput; //Initial input coming from the Protagonist script
	[NonSerialized] public Vector3 movementVector; //Final movement vector, manipulated by the StateMachine actions
	[NonSerialized] public ControllerColliderHit lastHit;
	[NonSerialized] public bool isRunning; // Used when using the keyboard to run, brings the normalised speed to 1

	public const float GRAVITY_MULTIPLIER = 5f;
	public const float MAX_FALL_SPEED = -50f;
	public const float MAX_RISE_SPEED = 100f;
	public const float GRAVITY_COMEBACK_MULTIPLIER = .03f;
	public const float GRAVITY_DIVIDER = .6f;
	public const float AIR_RESISTANCE = 5f;

	private void Awake()
	{
		_animator = GetComponent<Animator>();
		_attacker = GetComponent<Attacker>();
		_characterController = GetComponent<CharacterController>();
		_damageable = GetComponent<Damageable>();

		if (_visualRoot == null && transform.childCount > 0)
			_visualRoot = transform.GetChild(0);

		if (_visualRoot != null)
			_defaultVisualLocalRotation = _visualRoot.localRotation;
	}

	private void OnControllerColliderHit(ControllerColliderHit hit)
	{
		lastHit = hit;
	}

	//Adds listeners for events being triggered in the InputReader script
	private void OnEnable()
	{
		_inputReader.JumpEvent += OnJumpInitiated;
		_inputReader.JumpCanceledEvent += OnJumpCanceled;
		_inputReader.MoveEvent += OnMove;
		_inputReader.StartedRunning += OnStartedRunning;
		_inputReader.StoppedRunning += OnStoppedRunning;
		_inputReader.AttackEvent += OnStartedAttack;
		_inputReader.LockOnEvent += OnToggleLockOn;
		_inputReader.DodgeEvent += OnDodge;
		_inputReader.ParryEvent += OnParry;

		if (_damageable != null)
			_damageable.OnIncomingAttack += TryParryIncomingAttack;
		//...
	}

	//Removes all listeners to the events coming from the InputReader script
	private void OnDisable()
	{
		_inputReader.JumpEvent -= OnJumpInitiated;
		_inputReader.JumpCanceledEvent -= OnJumpCanceled;
		_inputReader.MoveEvent -= OnMove;
		_inputReader.StartedRunning -= OnStartedRunning;
		_inputReader.StoppedRunning -= OnStoppedRunning;
		_inputReader.AttackEvent -= OnStartedAttack;
		_inputReader.LockOnEvent -= OnToggleLockOn;
		_inputReader.DodgeEvent -= OnDodge;
		_inputReader.ParryEvent -= OnParry;

		if (_damageable != null)
		{
			_damageable.OnIncomingAttack -= TryParryIncomingAttack;
			_damageable.IsInvulnerable = false;
		}

		ClearLockOn();
		RestoreVisualRotation();
		//...
	}

	// Input dedupe (prevents double-trigger if both InputAction event and direct device poll fire in the same frame)
	private int _lastLockOnFrame = -1;
	private int _lastDodgeFrame = -1;
	private int _lastParryFrame = -1;

	private void Update()
	{
		PollCombatInputFallback();
		UpdateComboState();
		UpdateLockOn();
		UpdateDodge();
		UpdateParry();
		RecalculateMovement();
	}

	private void PollCombatInputFallback()
	{
		if (_inputReader != null && !_inputReader.IsGameplayInputActive)
			return;

		Mouse mouse = Mouse.current;
		Keyboard kb = Keyboard.current;
		Gamepad pad = Gamepad.current;

		if ((mouse != null && mouse.middleButton.wasPressedThisFrame)
			|| (pad != null && pad.rightStickButton.wasPressedThisFrame))
		{
			OnToggleLockOn();
		}

		if ((kb != null && kb.leftCtrlKey.wasPressedThisFrame)
			|| (pad != null && pad.rightShoulder.wasPressedThisFrame))
		{
			OnDodge();
		}

		if ((kb != null && kb.qKey.wasPressedThisFrame)
			|| (pad != null && pad.leftShoulder.wasPressedThisFrame))
		{
			OnParry();
		}
	}

	private bool IsInAttackAnimation()
	{
		if (_animator == null)
			return false;

		AnimatorStateInfo current = _animator.GetCurrentAnimatorStateInfo(0);
		if (current.shortNameHash == s_caneHitHash || current.shortNameHash == s_caneHit2Hash)
			return true;

		if (_animator.IsInTransition(0))
		{
			AnimatorStateInfo next = _animator.GetNextAnimatorStateInfo(0);
			if (next.shortNameHash == s_caneHitHash || next.shortNameHash == s_caneHit2Hash)
				return true;
		}

		return false;
	}

	private void UpdateComboState()
	{
		if (_attackBufferTimer > 0f)
			_attackBufferTimer -= Time.deltaTime;

		if (_comboCooldownTimer > 0f)
			_comboCooldownTimer -= Time.deltaTime;

		bool inAttackAnimation = IsInAttackAnimation();

		// Safety: if we exited/interrupted an attack animation without hitting DisableWeapon event, force hitbox off.
		if (_wasInAttackAnimation && !inAttackAnimation)
		{
			if (_attacker != null)
				_attacker.DisableWeapon();

			if (!attackInput)
				_comboStep = 0;
		}

		_wasInAttackAnimation = inAttackAnimation;
	}

	private void UpdateLockOn()
	{
		if (LockOnTarget == null)
			return;

		float distance = Vector3.Distance(transform.position, LockOnTarget.transform.position);
		if (LockOnTarget.IsDead || !LockOnTarget.gameObject.activeInHierarchy || distance > _lockOnBreakRange)
		{
			ClearLockOn();
			return;
		}

		if (IsDodging)
			return;

		Vector3 toTarget = LockOnTarget.transform.position - transform.position;
		toTarget.y = 0f;
		if (toTarget.sqrMagnitude > 0.001f)
		{
			Quaternion targetRotation = Quaternion.LookRotation(toTarget.normalized, Vector3.up);
			transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, Time.deltaTime * _lockOnTurnSpeed);
		}
	}

	private void TryAcquireLockOn()
	{
		Camera cam = Camera.main;
		if (cam == null && _gameplayCameraTransform.isSet)
			cam = _gameplayCameraTransform.Value.GetComponent<Camera>();

#if UNITY_2023_1_OR_NEWER
		Damageable[] candidates = FindObjectsByType<Damageable>(FindObjectsSortMode.None);
#else
		Damageable[] candidates = FindObjectsOfType<Damageable>();
#endif

		Damageable bestTarget = null;
		float bestScore = float.MaxValue;

		foreach (Damageable candidate in candidates)
		{
			if (candidate == null || candidate == _damageable || candidate.IsDead || !candidate.gameObject.activeInHierarchy)
				continue;

			if (candidate.CompareTag(tag) || candidate.transform.IsChildOf(transform))
				continue;

			float distance = Vector3.Distance(transform.position, candidate.transform.position);
			if (distance > _lockOnRange)
				continue;

			float screenOffset = 0f;
			if (cam != null)
			{
				Vector3 vp = cam.WorldToViewportPoint(candidate.transform.position);
				if (vp.z <= 0f || vp.x < 0f || vp.x > 1f || vp.y < 0f || vp.y > 1f)
					continue;

				screenOffset = Vector2.Distance(new Vector2(vp.x, vp.y), new Vector2(0.5f, 0.5f));
			}

			float score = screenOffset * _lockOnScreenCenterWeight + (distance / _lockOnRange) * 0.25f;
			if (score < bestScore)
			{
				bestScore = score;
				bestTarget = candidate;
			}
		}

		if (bestTarget != null)
		{
			LockOnTarget = bestTarget;
			LockOnTarget.OnDie += OnLockOnTargetDied;
			LockOnTargetChanged?.Invoke(LockOnTarget.transform);
			Debug.Log($"[Combat] Locked on: {bestTarget.name}");
		}
		else
		{
			Debug.Log("[Combat] Lock-on: no valid target in range/view.");
		}
	}

	private void ClearLockOn()
	{
		if (LockOnTarget == null)
			return;

		LockOnTarget.OnDie -= OnLockOnTargetDied;
		LockOnTarget = null;
		LockOnTargetChanged?.Invoke(null);
	}

	private void OnLockOnTargetDied()
	{
		ClearLockOn();
	}

	private void UpdateDodge()
	{
		if (_dodgeCooldownTimer > 0f)
			_dodgeCooldownTimer -= Time.deltaTime;

		if (_invulnerabilityTimer > 0f)
		{
			_invulnerabilityTimer -= Time.deltaTime;
			if (_invulnerabilityTimer <= 0f && _damageable != null)
				_damageable.IsInvulnerable = false;
		}

		if (_dodgeTimer > 0f)
		{
			_dodgeTimer -= Time.deltaTime;
			if (_characterController != null && _characterController.enabled)
			{
				Vector3 step = _dodgeDirection * _dodgeSpeed + Vector3.down * 2f;
				_characterController.Move(step * Time.deltaTime);
			}

			// Temporary visual roll rotation on visual root until a dedicated Roll clip is added.
			if (_visualRoot != null && _dodgeDuration > 0.001f)
			{
				float t = 1f - Mathf.Clamp01(_dodgeTimer / _dodgeDuration);
				Vector3 localDir = transform.InverseTransformDirection(_dodgeDirection);
				Vector3 rollAxis = Vector3.Cross(Vector3.up, localDir);
				if (rollAxis.sqrMagnitude < 0.001f)
					rollAxis = Vector3.right;
				_visualRoot.localRotation = Quaternion.AngleAxis(t * 360f, rollAxis.normalized) * _defaultVisualLocalRotation;
				_visualModified = true;
			}

			if (_dodgeTimer <= 0f)
				RestoreVisualRotation();
		}
	}

	private void UpdateParry()
	{
		if (_parryCooldownTimer > 0f)
			_parryCooldownTimer -= Time.deltaTime;

		if (_parryWindowTimer > 0f)
		{
			_parryWindowTimer -= Time.deltaTime;

			// Temporary guard brace tilt until a dedicated Parry clip is added.
			if (_visualRoot != null)
			{
				_visualRoot.localRotation = Quaternion.Euler(_parryLeanAngle, 0f, 0f) * _defaultVisualLocalRotation;
				_visualModified = true;
			}

			if (_parryWindowTimer <= 0f)
			{
				RestoreVisualRotation();
				if (!_parrySucceeded)
				{
					// Parry missed: open recovery window.
					_parryRecoveryTimer = _parryRecoveryDuration;
					Debug.Log("[Combat] Parry missed - recovery open.");
				}
			}
		}
		else if (_parryRecoveryTimer > 0f)
		{
			_parryRecoveryTimer -= Time.deltaTime;
		}
		else if (_visualModified && !IsDodging)
		{
			RestoreVisualRotation();
		}
	}

	private void RestoreVisualRotation()
	{
		if (_visualRoot != null)
			_visualRoot.localRotation = _defaultVisualLocalRotation;
		_visualModified = false;
	}

	private bool TryParryIncomingAttack(int damage, GameObject attacker)
	{
		if (_parryWindowTimer <= 0f)
			return false;

		_parrySucceeded = true;
		_parryWindowTimer = 0f;
		_parryRecoveryTimer = 0f;
		_parryCooldownTimer = _parryCooldown;

		if (attacker != null && attacker.TryGetComponent(out Damageable attackerDamageable))
		{
			attackerDamageable.ApplyStagger(_parryStaggerDuration);
		}

		Debug.Log("[Combat] Parry SUCCESS! Enemy staggered.");
		return true;
	}

	private Vector3 GetCameraRelativeDirection(Vector2 input)
	{
		if (_gameplayCameraTransform.isSet)
		{
			Vector3 cameraForward = _gameplayCameraTransform.Value.forward;
			cameraForward.y = 0f;
			Vector3 cameraRight = _gameplayCameraTransform.Value.right;
			cameraRight.y = 0f;

			return cameraRight.normalized * input.x + cameraForward.normalized * input.y;
		}

		return new Vector3(input.x, 0f, input.y);
	}

	private void RecalculateMovement()
	{
		float targetSpeed;
		Vector3 adjustedMovement;

		if (IsLockedOn)
		{
			Vector3 toTarget = LockOnTarget.transform.position - transform.position;
			toTarget.y = 0f;
			Vector3 forward = toTarget.sqrMagnitude > 0.001f ? toTarget.normalized : transform.forward;
			Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
			adjustedMovement = right * _inputVector.x + forward * _inputVector.y;
		}
		else if (_gameplayCameraTransform.isSet)
		{
			adjustedMovement = GetCameraRelativeDirection(_inputVector);
		}
		else
		{
			//No CameraManager exists in the scene, so the input is just used absolute in world-space
			Debug.LogWarning("No gameplay camera in the scene. Movement orientation will not be correct.");
			adjustedMovement = new Vector3(_inputVector.x, 0f, _inputVector.y);
		}

		//Fix to avoid getting a Vector3.zero vector, which would result in the player turning to x:0, z:0
		if (_inputVector.sqrMagnitude == 0f)
			adjustedMovement = transform.forward * (adjustedMovement.magnitude + .01f);

		//Accelerate/decelerate
		targetSpeed = Mathf.Clamp01(_inputVector.magnitude);
		if (targetSpeed > 0f)
		{
			// This is used to set the speed to the maximum if holding the Shift key,
			// to allow keyboard players to "run"
			if (isRunning)
				targetSpeed = 1f;

			if (attackInput || IsParrying || IsInParryRecovery)
				targetSpeed = .05f;
		}

		if (IsDodging)
			targetSpeed = 0f;

		targetSpeed = Mathf.Lerp(_previousSpeed, targetSpeed, Time.deltaTime * 4f);

		movementInput = adjustedMovement.normalized * targetSpeed;

		_previousSpeed = targetSpeed;
	}

	//---- EVENT LISTENERS ----

	private void OnMove(Vector2 movement)
	{

		_inputVector = movement;
	}

	private void OnJumpInitiated()
	{
		jumpInput = true;
	}

	private void OnJumpCanceled()
	{
		jumpInput = false;
	}

	private void OnStoppedRunning() => isRunning = false;

	private void OnStartedRunning() => isRunning = true;


	private void OnToggleLockOn()
	{
		if (_lastLockOnFrame == Time.frameCount)
			return;
		_lastLockOnFrame = Time.frameCount;

		if (IsLockedOn)
			ClearLockOn();
		else
			TryAcquireLockOn();
	}

	private void OnDodge()
	{
		if (_lastDodgeFrame == Time.frameCount)
			return;
		_lastDodgeFrame = Time.frameCount;

		if (IsDodging || IsParrying || IsInParryRecovery || _dodgeCooldownTimer > 0f)
			return;

		// Do not dodge while airborne.
		if (_characterController != null && !_characterController.isGrounded)
		{
			Debug.Log("[Combat] Dodge ignored: airborne.");
			return;
		}

		Vector3 dir = _inputVector.sqrMagnitude > 0.01f
			? (IsLockedOn
				? (Vector3.Cross(Vector3.up, (LockOnTarget.transform.position - transform.position).normalized).normalized * _inputVector.x
					+ Vector3.ProjectOnPlane(LockOnTarget.transform.position - transform.position, Vector3.up).normalized * _inputVector.y)
				: GetCameraRelativeDirection(_inputVector))
			: -transform.forward;

		dir.y = 0f;
		if (dir.sqrMagnitude < 0.001f)
			dir = -transform.forward;

		_dodgeDirection = dir.normalized;
		_dodgeTimer = _dodgeDuration;
		_dodgeCooldownTimer = _dodgeCooldown;
		_invulnerabilityTimer = _dodgeInvulnerabilityDuration;

		if (_damageable != null)
			_damageable.IsInvulnerable = true;

		// Cancel pending attack and force hitbox off.
		attackInput = false;
		_attackBufferTimer = 0f;
		_comboStep = 0;
		if (_attacker != null)
			_attacker.DisableWeapon();

		// Temporary visual cue until a dedicated dodge/roll animation clip is added.
		if (_animator != null)
		{
			_animator.SetFloat(s_movingSpeedHash, 1f);
			_animator.CrossFadeInFixedTime(s_jumpStateHash, 0.05f, 0, 0f);
		}

		Debug.Log("[Combat] Dodge!");
	}

	private void OnParry()
	{
		if (_lastParryFrame == Time.frameCount)
			return;
		_lastParryFrame = Time.frameCount;

		if (IsDodging || IsParrying || IsInParryRecovery || _parryCooldownTimer > 0f)
			return;

		if (_characterController != null && !_characterController.isGrounded)
			return;

		_parrySucceeded = false;
		_parryWindowTimer = _parryWindow;

		// Cancel pending attack and force hitbox off.
		attackInput = false;
		_attackBufferTimer = 0f;
		_comboStep = 0;
		if (_attacker != null)
			_attacker.DisableWeapon();

		// Temporary brace animation using existing Land state (does not trigger weapon hitbox events).
		if (_animator != null)
			_animator.CrossFadeInFixedTime(s_landStateHash, 0.04f, 0, 0f);

		Debug.Log("[Combat] Parry window active!");
	}

	private void OnStartedAttack()
	{
		if (_comboCooldownTimer > 0f || IsDodging || IsParrying || IsInParryRecovery)
			return;

		_attackBufferTimer = _attackBufferDuration;
		attackInput = true;
	}

	// Triggered from Animation Event
	public void ConsumeAttackInput()
	{
		_comboStep++;

		if (_comboStep >= _maxComboHits)
		{
			// Final hit of the combo: stop chaining and apply brief recovery cooldown.
			_comboStep = 0;
			_attackBufferTimer = 0f;
			_comboCooldownTimer = _comboCooldownAfterFinalHit;
			attackInput = false;
			return;
		}

		// Keep attackInput active only if player pressed Attack within the buffer window for the follow-up hit.
		if (_attackBufferTimer > 0f)
		{
			_attackBufferTimer = 0f;
			attackInput = true;
		}
		else
		{
			attackInput = false;
		}
	}
}
