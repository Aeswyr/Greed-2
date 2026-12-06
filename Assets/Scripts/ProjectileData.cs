using System;
using System.Runtime.InteropServices;
using Mirror;
using Mirror.RemoteCalls;
using Unity.Mathematics;
using Unity.Mathematics.Geometry;
using UnityEngine;

public class ProjectileData : NetworkBehaviour
{
	[SerializeField]
	private AnimationLibrary anims;

	[SerializeField]
	private Animator animator;
	[SerializeField] private Rigidbody2D rbody;
	[SerializeField] private SpriteRenderer sprite;
	[SerializeField]private ParticleSystem drillVFX;
	[SerializeField]private ParticleSystem tracerVFX;

	[SerializeField] private GameObject[] spawnablePrefabs;
	[SerializeField] private AnimationCurve boomerangFire;
	[SerializeField] private AnimationCurve boomerangReturn;
	[SerializeField] private GameObject beamHolder;
	[SerializeField] private SpriteRenderer beamSegment;
	[SerializeField] private SpriteRenderer beamImpact;

	[SyncVar]
	private int animIndex;

	[SyncVar]
	private AttackBuilder hitbox;

	[SyncVar]
	private bool destroyOnWorldImpact;

	[SyncVar]
	private bool destroyOnEntityImpact;

	[SyncVar]
	private bool flipSprite;

	[SyncVar]
	private ParticleType particleType;
	
	[SyncVar]
	private UniqueProjectile uniqueFunction;
	[SyncVar]
	private Transform owner;
	[SyncVar]
	private Vector3 origin;

	private bool destroyAfterDelay = false;

	private float destroyDelay;

	private Vector2 speed;
	private float startTime;
	private bool returning;


	private void Start()
	{
		hitbox.SetParent(transform).Finish();
		if (animIndex != -1) {
			AnimatorOverrideController animatorOverrideController = new AnimatorOverrideController(animator.runtimeAnimatorController);
			animatorOverrideController["projectile"] = anims[animIndex];
			animator.runtimeAnimatorController = animatorOverrideController;
			sprite.flipX = flipSprite;
		} else
		{
			sprite.enabled = false;
		}

		speed = rbody.linearVelocity;

		startTime = Time.time;

		if (uniqueFunction == UniqueProjectile.BULLET)
		{
			Vector2 dist = origin - transform.position;

			var shape = tracerVFX.shape;
			shape.radius = dist.magnitude / 2;
			shape.rotation = Quaternion.FromToRotation(Vector3.right, dist).eulerAngles;
			shape.position = (Vector3)dist / 2;

			tracerVFX.Play();
		}

		if (uniqueFunction == UniqueProjectile.BEAM)
		{
			beamHolder.SetActive(true);

			int facing = (int)Mathf.Sign((transform.position - origin).x);
			int length = (int)(transform.position - origin).magnitude + 1;

			beamSegment.size = new Vector2(length, beamSegment.size.y);
			beamSegment.transform.localPosition = new Vector2(-facing * length / 2, 0);
			beamImpact.transform.localPosition = new Vector2(-facing * 0.5f, 0);
			beamImpact.flipX = facing < 0;
		} else
		{
			beamHolder.SetActive(false);
		}
	}

	public void Init(int animIndex, AttackBuilder hitbox, bool destroyOnWorldImpact, bool destroyOnEntityImpact, bool flipSprite, Vector3 origin, int uniqueFunction, ParticleType particleType, Transform owner)
	{
		this.hitbox = hitbox;
		this.destroyOnEntityImpact = destroyOnEntityImpact;
		this.destroyOnWorldImpact = destroyOnWorldImpact;
		this.animIndex = animIndex;
		this.flipSprite = flipSprite;
		this.particleType = particleType;
		this.uniqueFunction = (UniqueProjectile)uniqueFunction;
		this.origin = origin;
		this.owner = owner;
	}

	public void ApplyLifetime(float lifetime)
	{
		destroyAfterDelay = true;
		destroyDelay = Time.time + lifetime;
	}

	private void FixedUpdate()
	{
		if (isServer && destroyAfterDelay && Time.time > destroyDelay)
		{
			destroyAfterDelay = false;
			NetworkServer.Destroy(gameObject);
			VFXManager.Instance.CreateVFX(particleType, transform.position, flip: false);
		}

		if (isServer && uniqueFunction == UniqueProjectile.BOOMERANG)
		{

			if (returning)
			{
				rbody.linearVelocity = boomerangReturn.Evaluate(Time.time - startTime) * speed;

				if ((owner.transform.position - transform.position).sqrMagnitude < 9f)
				{
					owner.GetComponent<PlayerController>().ResetCooldown();
					NetworkServer.Destroy(gameObject);
				}
			}
			else
				rbody.linearVelocity = boomerangFire.Evaluate(Time.time - startTime) * speed;

			if (!returning && Time.time > startTime + boomerangFire[boomerangFire.length - 1].time)
				StartBoomerangReturning();
			
		}
	}

	private void StartBoomerangReturning()
	{
		returning = true;
		startTime = Time.time;
		speed = speed.magnitude * (owner.transform.position - transform.position).normalized;
		transform.localRotation = Quaternion.FromToRotation(Vector2.right, speed);
	}

	[Command(requiresAuthority = false)]
	public void OnWorldCollide()
	{
		if (uniqueFunction == UniqueProjectile.BOOMERANG && !returning)
		{
			transform.position += - 0.02f * (Vector3)speed;
			StartBoomerangReturning();
			return;
		}


		if (destroyOnWorldImpact)
			DestoryProjectile();

		if (uniqueFunction == UniqueProjectile.BOMB)
		{
			AttackBuilder.GetAttack(owner).SetParent(transform).SetSize(new Vector2(10f, 10f)).SetDuration(0.2f)
				.MakeProjectile(transform.position)
				.DisableWorldImpact()
				.DisableEntityImpact()
				.SetAnimation(5)
				.SetLifetime(0.85f)
				.Finish();
		}

		if (uniqueFunction == UniqueProjectile.DRILL)
		{
			NotifyVFXStart();
			rbody.linearVelocity = 20 * rbody.linearVelocity.normalized;

			[ClientRpc] void NotifyVFXStart()
			{
				drillVFX.Play();
			}
		}
	}

	private void CreateArrowPickup() {
		var arrowSpawn = Instantiate(spawnablePrefabs[0], transform.position, transform.rotation, GameManager.Instance.GetLevelObjectRoot());

		var arrow = arrowSpawn.GetComponent<ArrowPickupController>();
		arrow.SetOwner(owner);

		NetworkServer.Spawn(arrowSpawn);
	}

	[Command(requiresAuthority = false)] public void OnWorldExit() {
		if (uniqueFunction == UniqueProjectile.DRILL) {
			NotifyVFXStop();
			rbody.linearVelocity = 40 * rbody.linearVelocity.normalized;

			[ClientRpc] void NotifyVFXStop() {
				drillVFX.Stop();
			}
		}
	}

	[Command(requiresAuthority = false)]
	public void OnEntityCollide()
	{
		if (destroyOnEntityImpact)
			DestoryProjectile();
	}

	
	public void OnProjectileCollide(Transform other)
	{
		if (other == null)
			return;

		var proj = other.GetComponentInParent<ProjectileData>();

		if (uniqueFunction == UniqueProjectile.SANDBLAST
			&& proj.uniqueFunction != UniqueProjectile.SANDBLAST
			&& proj.owner != owner) {
			proj.DestoryProjectile();
		}
	}

	public void DestoryProjectile()
	{
		if (isServer)
		{
			Destroy();
		} else
		{
			SyncDestroy();
		}

		[Command(requiresAuthority = false)] void SyncDestroy() {
			Destroy();
		}

		void Destroy() {
			if (uniqueFunction == UniqueProjectile.ARROW)
			{
				CreateArrowPickup();
			}

			NetworkServer.Destroy(gameObject);
			if (particleType != ParticleType.NONE)
				VFXManager.Instance.CreateVFX(particleType, transform.position, flip: false);
		}
	}

	public bool IsLocalCoin(Transform owner)
	{
		return uniqueFunction == UniqueProjectile.COIN && this.owner == owner;
	}
}

public enum UniqueProjectile {
	DEFAULT, DRILL, BOMB, ARROW, BOOMERANG, COIN, BULLET, SANDBLAST, BEAM
}
