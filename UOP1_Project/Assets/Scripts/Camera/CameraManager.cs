using System;
using UnityEngine;

using System.Collections;

public class CameraManager : MonoBehaviour
{
	public InputReader inputReader;
	public Camera mainCamera;
	public Unity.Cinemachine.CinemachineFreeLook freeLookVCam;
	public Unity.Cinemachine.CinemachineImpulseSource impulseSource;
	private bool _isRMBPressed;

	[SerializeField][Range(.5f, 3f)] private float _speedMultiplier = 1f; //TODO: make this modifiable in the game settings											
	[SerializeField] private TransformAnchor _cameraTransformAnchor = default;
	[SerializeField] private TransformAnchor _protagonistTransformAnchor = default;

	[Header("Listening on channels")]
	[Tooltip("The CameraManager listens to this event, fired by protagonist GettingHit state, to shake camera")]
	[SerializeField] private VoidEventChannelSO _camShakeEvent = default;

	[Header("Mouse Look")]
	[SerializeField] private bool _lockCursorInGameplay = true;
	[SerializeField] private bool _requireRightMouseToRotate = false;

	[Header("Combat - Lock On")]
	[SerializeField][Range(0f, 1f)] private float _lockOnLookAtBias = 0.45f;
	[SerializeField] private float _lockOnHeightOffset = 1.0f;
	[SerializeField] private float _lockOnFollowSpeed = 10f;

	private bool _cameraMovementLock = false;
	private Protagonist _protagonist;
	private Transform _lockOnTarget;
	private Transform _lockOnMidpoint;
	private bool _wasGameplayInputActive;

	private void OnEnable()
	{
		inputReader.CameraMoveEvent += OnCameraMove;
		inputReader.EnableMouseControlCameraEvent += OnEnableMouseControlCamera;
		inputReader.DisableMouseControlCameraEvent += OnDisableMouseControlCamera;

		_protagonistTransformAnchor.OnAnchorProvided += SetupProtagonistVirtualCamera;
		_camShakeEvent.OnEventRaised += impulseSource.GenerateImpulse;

		_cameraTransformAnchor.Provide(mainCamera.transform);
	}

	private void OnDisable()
	{
		inputReader.CameraMoveEvent -= OnCameraMove;
		inputReader.EnableMouseControlCameraEvent -= OnEnableMouseControlCamera;
		inputReader.DisableMouseControlCameraEvent -= OnDisableMouseControlCamera;

		_protagonistTransformAnchor.OnAnchorProvided -= SetupProtagonistVirtualCamera;
		_camShakeEvent.OnEventRaised -= impulseSource.GenerateImpulse;

		UnbindProtagonist();

		Cursor.lockState = CursorLockMode.None;
		Cursor.visible = true;

		_cameraTransformAnchor.Unset();
	}

	private void Update()
	{
		if (!_lockCursorInGameplay || inputReader == null)
			return;

		bool gameplayActive = inputReader.IsGameplayInputActive;
		if (gameplayActive)
		{
			if (Cursor.lockState != CursorLockMode.Locked || Cursor.visible)
			{
				Cursor.lockState = CursorLockMode.Locked;
				Cursor.visible = false;
			}
		}
		else if (_wasGameplayInputActive)
		{
			Cursor.lockState = CursorLockMode.None;
			Cursor.visible = true;
			if (freeLookVCam != null)
			{
				freeLookVCam.m_XAxis.m_InputAxisValue = 0f;
				freeLookVCam.m_YAxis.m_InputAxisValue = 0f;
			}
		}

		_wasGameplayInputActive = gameplayActive;
	}

	private void OnDestroy()
	{
		if (_lockOnMidpoint != null)
			Destroy(_lockOnMidpoint.gameObject);
	}

	private void LateUpdate()
	{
		if (_lockOnTarget == null || !_protagonistTransformAnchor.isSet || freeLookVCam == null)
			return;

		Transform player = _protagonistTransformAnchor.Value;
		if (_lockOnMidpoint == null)
		{
			GameObject midpointObj = new GameObject("LockOnMidpoint");
			midpointObj.hideFlags = HideFlags.HideInHierarchy;
			_lockOnMidpoint = midpointObj.transform;
		}

		// Keep LookAt smoothly centered between player and locked enemy without fighting Cinemachine's X-axis.
		Vector3 desiredMidpoint = Vector3.Lerp(player.position, _lockOnTarget.position, _lockOnLookAtBias) + Vector3.up * _lockOnHeightOffset;
		_lockOnMidpoint.position = Vector3.Lerp(_lockOnMidpoint.position, desiredMidpoint, Time.deltaTime * _lockOnFollowSpeed);
		freeLookVCam.m_XAxis.m_InputAxisValue = 0f;
		freeLookVCam.m_YAxis.m_InputAxisValue = 0f;
	}

	private void BindProtagonist(Transform target)
	{
		UnbindProtagonist();

		if (target != null && target.TryGetComponent(out Protagonist protagonist))
		{
			_protagonist = protagonist;
			_protagonist.LockOnTargetChanged += OnLockOnTargetChanged;
			OnLockOnTargetChanged(_protagonist.LockOnTarget != null ? _protagonist.LockOnTarget.transform : null);
		}
	}

	private void UnbindProtagonist()
	{
		if (_protagonist != null)
		{
			_protagonist.LockOnTargetChanged -= OnLockOnTargetChanged;
			_protagonist = null;
		}
		_lockOnTarget = null;
	}

	private void OnLockOnTargetChanged(Transform newTarget)
	{
		_lockOnTarget = newTarget;

		if (freeLookVCam == null || !_protagonistTransformAnchor.isSet)
			return;

		if (_lockOnTarget != null)
		{
			if (_lockOnMidpoint == null)
			{
				GameObject midpointObj = new GameObject("LockOnMidpoint");
				midpointObj.hideFlags = HideFlags.HideInHierarchy;
				_lockOnMidpoint = midpointObj.transform;
			}

			Transform player = _protagonistTransformAnchor.Value;
			_lockOnMidpoint.position = Vector3.Lerp(player.position, _lockOnTarget.position, _lockOnLookAtBias) + Vector3.up * _lockOnHeightOffset;
			freeLookVCam.LookAt = _lockOnMidpoint;
			freeLookVCam.m_XAxis.m_InputAxisValue = 0f;
			freeLookVCam.m_YAxis.m_InputAxisValue = 0f;
		}
		else
		{
			freeLookVCam.LookAt = _protagonistTransformAnchor.Value;
		}
	}

	private void Start()
	{
		//Setup the camera target if the protagonist is already available
		if(_protagonistTransformAnchor.isSet)
			SetupProtagonistVirtualCamera();
	}

	private void OnEnableMouseControlCamera()
	{
		_isRMBPressed = true;

		Cursor.lockState = CursorLockMode.Locked;
		Cursor.visible = false;

		StartCoroutine(DisableMouseControlForFrame());
	}

	IEnumerator DisableMouseControlForFrame()
	{
		_cameraMovementLock = true;
		yield return new WaitForEndOfFrame();
		_cameraMovementLock = false;
	}

	private void OnDisableMouseControlCamera()
	{
		_isRMBPressed = false;

		if (!_lockCursorInGameplay || inputReader == null || !inputReader.IsGameplayInputActive)
		{
			Cursor.lockState = CursorLockMode.None;
			Cursor.visible = true;
		}

		// when mouse control is disabled, the input needs to be cleared
		// or the last frame's input will 'stick' until the action is invoked again
		if (_requireRightMouseToRotate)
		{
			freeLookVCam.m_XAxis.m_InputAxisValue = 0;
			freeLookVCam.m_YAxis.m_InputAxisValue = 0;
		}
	}

	private void OnCameraMove(Vector2 cameraMovement, bool isDeviceMouse)
	{
		if (_cameraMovementLock || _lockOnTarget != null)
			return;

		if (inputReader != null && !inputReader.IsGameplayInputActive)
			return;

		if (_requireRightMouseToRotate && isDeviceMouse && !_isRMBPressed)
			return;

		//Using a "fixed delta time" if the device is mouse,
		//since for the mouse we don't have to account for frame duration
		float deviceMultiplier = isDeviceMouse ? 0.02f : Time.deltaTime;

		freeLookVCam.m_XAxis.m_InputAxisValue = cameraMovement.x * deviceMultiplier * _speedMultiplier;
		freeLookVCam.m_YAxis.m_InputAxisValue = cameraMovement.y * deviceMultiplier * _speedMultiplier;
	}

	/// <summary>
	/// Provides Cinemachine with its target, taken from the TransformAnchor SO containing a reference to the player's Transform component.
	/// This method is called every time the player is reinstantiated.
	/// </summary>
	public void SetupProtagonistVirtualCamera()
	{
		Transform target = _protagonistTransformAnchor.Value;

		freeLookVCam.Follow = target;
		freeLookVCam.LookAt = target;
		freeLookVCam.OnTargetObjectWarped(target, target.position - freeLookVCam.transform.position - Vector3.forward);
		BindProtagonist(target);
	}
}
