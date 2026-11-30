using System.Collections.Generic;
using PirateGame.Combat;
using PirateGame.Quests;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PirateGame.Ships
{
    /// <summary>
    /// Base for everything the player can use on deck: wheel, sail ropes, anchor, cannons, ladder.
    /// Built on the project's <see cref="Interactable"/>, so the player's InteractionController
    /// shows the "[E] …" prompt and fires it — no extra input wiring.
    ///
    /// "Occupied" stations (wheel, rope, cannon) hold the player in place: their movement input
    /// is switched off (like PlayerControlLock, but the cursor stays locked) until they press E
    /// again. Only one station can be in use at a time — <see cref="Active"/>.
    /// </summary>
    public abstract class ShipStation : Interactable
    {
        [Header("Ship station")]
        [Tooltip("Filled automatically from the parent ShipController.")]
        [SerializeField] protected ShipController ship;
        [Tooltip("Where the player stands while using this station (optional).")]
        [SerializeField] protected Transform standPoint;

        /// <summary>The station the local player is using right now (null = walking around).</summary>
        public static ShipStation Active { get; private set; }

        public ShipController Ship => ship;
        public Transform StandPoint => standPoint;
        public bool IsInUse => Active == this;
        protected GameObject Occupant { get; private set; }

        /// <summary>True = the player stays at the station until they leave it. False = one-shot use.</summary>
        protected virtual bool Occupiable => true;
        /// <summary>True = mouse look of the player camera is switched off while here.</summary>
        protected virtual bool LocksCameraLook => false;
        /// <summary>Controls hint shown by the HUD while this station is in use.</summary>
        public virtual string ControlsHint => "E  Leave";

        protected virtual void Awake()
        {
            if (ship == null) ship = GetComponentInParent<ShipController>();
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            if (ship == null) ship = GetComponentInParent<ShipController>();
        }

        protected override void OnDisable()
        {
            if (Active == this) Release();
            base.OnDisable();
        }

        public override bool CanInteract(GameObject player)
        {
            if (Active == this) return true;                 // so E leaves again
            if (Active != null) return false;                // busy at another station
            if (ship == null || ship.IsDestroyed || !ship.AllowPlayerStations) return false;
            return IsAvailable(player);
        }

        /// <summary>Extra conditions for starting to use this station.</summary>
        protected virtual bool IsAvailable(GameObject player) => true;

        public override void Interact(GameObject player)
        {
            if (!Occupiable) { Use(player); return; }
            if (Active == this) Release();
            else Occupy(player);
        }

        /// <summary>One-shot use for non-occupiable stations.</summary>
        protected virtual void Use(GameObject player) { }

        protected void Occupy(GameObject player)
        {
            if (Active != null) Active.Release();
            Active = this;
            Occupant = player;
            ShipPlayerLock.Lock(player, LocksCameraLook);
            if (standPoint != null)
            {
                Vector3 f = standPoint.forward; f.y = 0f;
                Quaternion? rot = null;
                if (f.sqrMagnitude > 0.001f) rot = Quaternion.LookRotation(f);
                QuestPlayer.Teleport(standPoint.position, rot);
            }
            OnOccupied();
        }

        /// <summary>Stop using this station and give the player their controls back.</summary>
        public void Release()
        {
            if (Active != this) return;
            OnReleased();
            Active = null;
            Occupant = null;
            ShipPlayerLock.Unlock();
        }

        protected virtual void OnOccupied() { }
        protected virtual void OnReleased() { }

        /// <summary>Per-frame controls while in use (not called while a menu/dialogue is open).</summary>
        protected virtual void StationUpdate(float dt) { }

        protected virtual void Update()
        {
            if (Active != this) return;
            if (Occupant == null || ship == null || ship.IsDestroyed)
            {
                Release();
                return;
            }
            var hp = Occupant.GetComponent<Health>();
            if (hp != null && hp.IsDead) { Release(); return; }
            if (standPoint != null && (Occupant.transform.position - standPoint.position).sqrMagnitude > 16f)
            {
                // Got separated from the station (knocked off, fell through) — put them back on deck.
                Release();
                ship.RescuePlayer();
                return;
            }
            if (PlayerControlLock.IsLocked) return;
            StationUpdate(Time.deltaTime);
        }

        protected override void OnDrawGizmosSelected()
        {
            base.OnDrawGizmosSelected();
            if (standPoint == null) return;
            Gizmos.color = Color.green;
            Gizmos.DrawWireSphere(standPoint.position + Vector3.up * 0.9f, 0.3f);
            Gizmos.DrawLine(standPoint.position, standPoint.position + standPoint.forward * 0.8f);
        }

        // Shared input helpers (raw devices, like InteractionController).
        protected static float Axis(Key negative, Key positive, Key negAlt = Key.None, Key posAlt = Key.None)
        {
            Keyboard kb = Keyboard.current;
            if (kb == null) return 0f;
            float v = 0f;
            if (kb[positive].isPressed || (posAlt != Key.None && kb[posAlt].isPressed)) v += 1f;
            if (kb[negative].isPressed || (negAlt != Key.None && kb[negAlt].isPressed)) v -= 1f;
            return v;
        }

        protected static bool Pressed(Key k) => Keyboard.current != null && Keyboard.current[k].wasPressedThisFrame;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetActive() => Active = null;
    }

    /// <summary>
    /// Freezes the player's own movement (and optionally camera look) while they work a ship
    /// station. Same approach as PlayerControlLock — disable the player's action maps so the
    /// state machine reads zero input and idles — but leaves the cursor locked.
    /// </summary>
    public static class ShipPlayerLock
    {
        private static readonly List<InputActionMap> disabledMaps = new List<InputActionMap>();
        private static readonly List<Behaviour> disabledBehaviours = new List<Behaviour>();
        public static bool IsLocked { get; private set; }

        public static void Lock(GameObject player, bool lockCameraLook)
        {
            if (IsLocked) Unlock();
            IsLocked = true;

            PlayerInput input = player != null ? player.GetComponent<PlayerInput>() : null;
            if (input != null && input.actions != null)
            {
                foreach (InputActionMap map in input.actions.actionMaps)
                {
                    if (!map.enabled) continue;
                    disabledMaps.Add(map);
                    map.Disable();
                }
            }

            if (lockCameraLook)
            {
                foreach (var axis in Object.FindObjectsByType<CinemachineInputAxisController>())
                {
                    if (!axis.enabled) continue;
                    axis.enabled = false;
                    disabledBehaviours.Add(axis);
                }
            }
        }

        public static void Unlock()
        {
            if (!IsLocked) return;
            IsLocked = false;
            foreach (InputActionMap map in disabledMaps) map?.Enable();
            disabledMaps.Clear();
            foreach (Behaviour b in disabledBehaviours) if (b != null) b.enabled = true;
            disabledBehaviours.Clear();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            IsLocked = false;
            disabledMaps.Clear();
            disabledBehaviours.Clear();
        }
    }
}
