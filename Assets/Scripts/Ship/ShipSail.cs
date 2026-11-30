using UnityEngine;

namespace PirateGame.Ships
{
    /// <summary>
    /// Sail visual (spec §9 "Sail open/close"). Follows the ship's sail level smoothly.
    ///  • Scale mode: scales the sail object on its local Y (put the pivot on the top edge, at the yard).
    ///  • Animator mode: if an Animator is assigned it gets a float parameter (default "SailLevel", 0..1)
    ///    instead — use this for a proper furling animation on the final model.
    /// </summary>
    public class ShipSail : MonoBehaviour
    {
        [SerializeField] private ShipController ship;
        [Tooltip("Optional. If set, drives this float parameter instead of scaling.")]
        [SerializeField] private Animator animator;
        [SerializeField] private string animatorParameter = "SailLevel";
        [Tooltip("Object to scale. Defaults to this transform.")]
        [SerializeField] private Transform sailVisual;
        [Tooltip("Height of the sail when fully raised (furled), as a fraction.")]
        [SerializeField, Range(0.02f, 1f)] private float furledScale = 0.1f;
        [Tooltip("How much the sail bellies out (local Z) at full sail vs furled.")]
        [SerializeField, Range(0f, 1f)] private float furledBelly = 0.4f;
        [Tooltip("Seconds-ish for the visual to catch up with the ropes.")]
        [SerializeField] private float followSpeed = 1.2f;
        [Tooltip("Gentle flapping while the sail is down.")]
        [SerializeField] private float flutter = 0.015f;

        private Vector3 restScale;
        private float shown;
        private int paramHash;

        private void Awake()
        {
            if (ship == null) ship = GetComponentInParent<ShipController>();
            if (sailVisual == null) sailVisual = transform;
            restScale = sailVisual.localScale;
            paramHash = Animator.StringToHash(animatorParameter);
            shown = ship != null ? ship.SailLevel : 1f;
        }

        private void Update()
        {
            if (ship == null) return;
            shown = Mathf.MoveTowards(shown, ship.SailLevel, followSpeed * Time.deltaTime);

            if (animator != null)
            {
                animator.SetFloat(paramHash, shown);
                return;
            }

            float wave = 1f + Mathf.Sin(Time.time * 7.3f + transform.position.x) * flutter * shown;
            float y = Mathf.Lerp(furledScale, 1f, shown);
            float z = Mathf.Lerp(furledBelly, 1f, shown) * wave;
            sailVisual.localScale = new Vector3(restScale.x, restScale.y * y, restScale.z * z);
        }
    }
}
