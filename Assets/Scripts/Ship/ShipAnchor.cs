using UnityEngine;

namespace PirateGame.Ships
{
    /// <summary>
    /// The anchor capstan. E drops the anchor (the ship stops fast and becomes Docked) or raises
    /// it again (takes a few seconds — the ship is held until it's up). Works anywhere at sea.
    /// </summary>
    public class ShipAnchor : ShipStation
    {
        [Header("Anchor")]
        [SerializeField] private bool startLowered = true;
        [SerializeField] private float lowerTime = 1.2f;
        [SerializeField] private float raiseTime = 3f;
        [Tooltip("The anchor itself — moves down/up (optional).")]
        [SerializeField] private Transform anchorVisual;
        [SerializeField] private float dropDistance = 7f;
        [Tooltip("Capstan that spins while the chain moves (optional).")]
        [SerializeField] private Transform capstanVisual;
        [SerializeField] private Vector3 capstanAxis = Vector3.up;
        [Tooltip("Draws a chain from here to the anchor (optional).")]
        [SerializeField] private Transform chainStart;
        [SerializeField] private Material chainMaterial;

        private bool wantDown;
        private float progress; // 0 = stowed, 1 = on the bottom
        private Vector3 anchorRest;
        private LineRenderer chain;

        /// <summary>The anchor is down or still coming up — the ship is held in place.</summary>
        public bool Engaged => wantDown || progress > 0.02f;
        public bool IsDown => wantDown;
        public bool IsMoving => wantDown ? progress < 1f : progress > 0f;
        public float Progress => progress;

        protected override bool Occupiable => false;

        public override string PromptText
        {
            get
            {
                if (wantDown) return progress < 1f ? "Dropping anchor…" : "Raise anchor";
                return progress > 0f ? "Raising anchor…" : "Drop anchor";
            }
        }

        protected override void Awake()
        {
            base.Awake();
            wantDown = startLowered;
            progress = startLowered ? 1f : 0f;
            if (anchorVisual != null) anchorRest = anchorVisual.localPosition;
            if (chainStart != null && anchorVisual != null)
            {
                chain = gameObject.AddComponent<LineRenderer>();
                chain.positionCount = 2;
                chain.widthMultiplier = 0.06f;
                chain.useWorldSpace = true;
                chain.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                chain.sharedMaterial = chainMaterial != null ? chainMaterial : ShipFx.DefaultLineMaterial;
                chain.startColor = chain.endColor = new Color(0.12f, 0.12f, 0.13f);
            }
            ApplyVisual();
        }

        protected override void Use(GameObject player)
        {
            if (IsMoving) return; // let it finish
            SetLowered(!wantDown);
        }

        /// <summary>Drop or raise the anchor from code (AI, cutscenes, docking scripts).</summary>
        public void SetLowered(bool lowered)
        {
            if (wantDown == lowered) return;
            wantDown = lowered;
            ShipAudio.Play(ShipSound.AnchorChain, transform.position);
            if (lowered && ship != null) ShipHUD.NotifyFor(ship, "Anchor dropped");
        }

        protected override void Update()
        {
            base.Update();
            float before = progress;
            float rate = wantDown ? 1f / Mathf.Max(0.05f, lowerTime) : -1f / Mathf.Max(0.05f, raiseTime);
            progress = Mathf.Clamp01(progress + rate * Time.deltaTime);
            if (!Mathf.Approximately(before, progress))
            {
                if (capstanVisual != null) capstanVisual.Rotate(capstanAxis, (progress - before) * 900f, Space.Self);
                if (!wantDown && progress <= 0f && ship != null) ShipHUD.NotifyFor(ship, "Anchor raised");
            }
            ApplyVisual();
        }

        private void ApplyVisual()
        {
            if (anchorVisual != null)
            {
                // Drop in the ship's local "down" so it hangs straight under the hawse.
                float eased = wantDown ? progress * progress : Mathf.SmoothStep(0f, 1f, progress);
                anchorVisual.localPosition = anchorRest + anchorVisual.parent.InverseTransformDirection(Vector3.down) * (dropDistance * eased);
            }
            if (chain != null)
            {
                chain.enabled = progress > 0.01f;
                chain.SetPosition(0, chainStart.position);
                chain.SetPosition(1, anchorVisual.position);
            }
        }
    }
}
