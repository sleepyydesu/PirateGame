using UnityEngine;

namespace PirateGame.Enemies
{
    /// <summary>
    /// Re-scales the bone translations an enemy clip writes so that a rig built at a
    /// different scale than the clip can still play it.
    ///
    /// WHY THIS EXISTS: every clip in EnemyAnimator was recorded on the pirate rig
    /// (Assets/Pirate/Mesh/Pirate.FBX), whose root bone has scale 1 - its bones are
    /// positioned in metres, pelvis at local (0, 0.011, 0.968). The smuggler model
    /// (Assets/Prefabs/Characters/SmugglerEnemies/smuggler.blend) is the same
    /// skeleton exported from Blender in centimetres: root bone scale 0.01, pelvis
    /// at local (0, 1.056, 96.751). Those clips are generic (isHumanMotion is
    /// false), so Unity does not retarget them - it copies m_LocalPosition straight
    /// out of the clip onto the matching bone. The pelvis is therefore dragged from
    /// 96.751 to 0.9675, which lowers the whole body by 0.958m and buries the legs
    /// in the ground.
    ///
    /// Rotations are unitless so they carry over untouched; only translations need
    /// converting, and the ratio between the two spaces is exactly 1 / the rig
    /// root's scale (100 for this model).
    ///
    /// A bone the clip never moves keeps its bind position, which is already in this
    /// rig's own units, so it must not be rescaled. Those are told apart by distance:
    /// a driven bone sits a long way from where it started once it has been written
    /// in the foreign space.
    /// </summary>
    [RequireComponent(typeof(Animator))]
    [DefaultExecutionOrder(100)]
    public class EnemyRigSpaceAdapter : MonoBehaviour
    {
        [Tooltip("Multiplier applied to clip bone translations. 0 = derive it from the rig's root bone scale.")]
        [SerializeField] private float unitFactorOverride;

        private Transform[] bones;
        private Vector3[] restPositions;
        private float unitFactor = 1f;
        private bool ready;

        /// <summary>
        /// Awake rather than the first LateUpdate: the Animator has not written a
        /// pose yet, so the hierarchy still holds the bind pose that the clip values
        /// have to be converted against.
        /// </summary>
        private void Awake()
        {
            CaptureRestPose();
        }

        public void CaptureRestPose()
        {
            unitFactor = unitFactorOverride > 0f ? unitFactorOverride : ResolveUnitFactor(transform);

            if (Mathf.Approximately(unitFactor, 1f))
            {
                // Clip space and rig space already agree - nothing to do.
                enabled = false;
                return;
            }

            bones = GetComponentsInChildren<Transform>(true);
            restPositions = new Vector3[bones.Length];
            for (int i = 0; i < bones.Length; i++) restPositions[i] = bones[i].localPosition;

            ready = bones.Length > 0;
        }

        /// <summary>
        /// The rig's unit conversion lives on the skeleton's root bone (0.01 for a
        /// centimetre export), so the smallest scale in the hierarchy is the ratio
        /// between the clip's metres and this rig's units.
        /// </summary>
        private static float ResolveUnitFactor(Transform modelRoot)
        {
            float smallest = 1f;
            Transform[] all = modelRoot.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                float scale = Mathf.Abs(all[i].localScale.x);
                if (scale > 0.00001f && scale < smallest) smallest = scale;
            }

            // Only a real unit conversion is worth acting on; a one-off scaled prop
            // in the hierarchy must not switch it on.
            return smallest < 0.5f ? 1f / smallest : 1f;
        }

        /// <summary>
        /// Runs after the Animator has written its pose for the frame, so the values
        /// being read here are the clip's.
        /// </summary>
        private void LateUpdate()
        {
            if (!ready) return;
            Apply();
        }

        public void Apply()
        {
            if (bones == null) return;

            for (int i = 0; i < bones.Length; i++)
            {
                Transform bone = bones[i];
                Vector3 written = bone.localPosition;
                Vector3 rest = restPositions[i];

                // Untouched bones still hold their bind position; leave them be.
                float tolerance = Mathf.Max(0.5f, rest.magnitude * 0.02f);
                if ((written - rest).sqrMagnitude <= tolerance * tolerance) continue;

                bone.localPosition = written * unitFactor;
            }
        }
    }
}
