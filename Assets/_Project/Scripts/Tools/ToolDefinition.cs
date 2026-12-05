using UnityEngine;
using DeforestTheForest.Audio;
using DeforestTheForest.Core;

namespace DeforestTheForest.Tools
{
    [CreateAssetMenu(menuName = "Deforest The Forest/Tools/Tool Definition", fileName = "ToolDef_New")]
    public class ToolDefinition : ScriptableObject
    {
        [Header("Identity")]
        [SerializeField] private string toolId = "starter_axe";
        [SerializeField] private string displayName = "Starter Axe";
        [SerializeField] private ToolCategory category = ToolCategory.Axe;
        [Min(1)]
        [SerializeField] private int toolTier = 1;
        [SerializeField] private Sprite icon;

        [Header("Performance")]
        [Tooltip("Base chop damage (Axe/Saw) or base debark progress per stroke (Debarker).")]
        [Min(1f)]
        [SerializeField] private float basePower = 15f;
        [Min(0.1f)]
        [SerializeField] private float baseSwingCooldown = 0.6f;
        [Tooltip("Delay from swing start until the hit raycast executes.")]
        [Min(0f)]
        [SerializeField] private float hitDelaySeconds = 0.14f;
        [Min(0.5f)]
        [SerializeField] private float hitRange = 3.2f;
        [Min(0f)]
        [SerializeField] private float hitSphereRadius = 0.15f;

        [Header("Visuals & Feedback")]
        [SerializeField] private GameObject viewModelPrefab;
        [SerializeField] private float cameraImpulseStrength = 0.08f;
        [SerializeField] private AudioCueDefinition swingCue;
        [SerializeField] private AudioCueDefinition critHitCue;

        public string ToolId => toolId;
        public string DisplayName => displayName;
        public ToolCategory Category => category;
        public int ToolTier => toolTier;
        public Sprite Icon => icon;
        public float BasePower => basePower;
        public float BaseSwingCooldown => baseSwingCooldown;
        public float HitDelaySeconds => hitDelaySeconds;
        public float HitRange => hitRange;
        public float HitSphereRadius => hitSphereRadius;
        public GameObject ViewModelPrefab => viewModelPrefab;
        public float CameraImpulseStrength => cameraImpulseStrength;
        public AudioCueDefinition SwingCue => swingCue;
        public AudioCueDefinition CritHitCue => critHitCue;
    }
}
