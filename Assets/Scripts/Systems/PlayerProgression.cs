using System;
using UnityEngine;

namespace PirateGame.Progression
{
    /// <summary>
    /// Implement this interface on the player's existing health component.
    /// The implementation should increase max health and then restore current health to max health.
    /// </summary>
    public interface ILevelUpHealth
    {
        void IncreaseMaxHealthAndRestore(float amount);
    }

    /// <summary>
    /// Owns player doubloons, cumulative XP, and level progression.
    /// Other systems communicate with it through public methods and events.
    /// XP thresholds are cumulative totals required to attain levels 2, 3, 4, and 5.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-300)] // restore saved values before HUDs read them in OnEnable/Start
    public sealed class PlayerProgression : MonoBehaviour
    {
        public const int MaximumLevel = 5;

        private static readonly int[] DefaultXpThresholds = { 100, 250, 500, 1000 };
        private static readonly int[] DefaultLevelHealthBonuses = { 20, 25, 35, 50 };

        [Header("Starting Values")]
        [SerializeField, Min(0)] private int startingDoubloons = 0;

        [Header("Level Progression")]
        [Tooltip("Cumulative total XP needed to reach levels 2, 3, 4, and 5, respectively.")]
        [SerializeField, Min(1)] private int[] xpThresholds = { 100, 250, 500, 1000 };

        [Tooltip("Maximum-health gained when reaching levels 2, 3, 4 and 5. Later levels pay out " +
                 "more because they also cost more XP.")]
        [SerializeField] private int[] levelUpHealthBonus = { 20, 25, 35, 50 };

        [Tooltip("Drag the player's existing Health component here. It must implement ILevelUpHealth.")]
        [SerializeField] private MonoBehaviour healthTarget;

        private int doubloons;
        private int totalExperience;
        private int currentLevel = 1;
        private bool hasWarnedAboutHealthTarget;

        public int Doubloons => doubloons;
        public int TotalExperience => totalExperience;
        public int CurrentLevel => currentLevel;
        /// <summary>Cumulative XP at which the current rank began.</summary>
        public int CurrentLevelXpStart => currentLevel <= 1 ? 0 : xpThresholds[currentLevel - 2];
        public int NextLevelXpThreshold => currentLevel >= MaximumLevel ? 0 : xpThresholds[currentLevel - 1];

        /// <summary>True once the player has reached <see cref="MaximumLevel"/>.</summary>
        public bool IsMaximumLevel => currentLevel >= MaximumLevel;

        /// <summary>Invoked after the player's doubloon total changes.</summary>
        public event Action<int> MoneyChanged;

        /// <summary>Invoked after XP changes. Arguments: total XP, next-level cumulative threshold (0 at max level).</summary>
        public event Action<int, int> ExperienceChanged;

        /// <summary>Invoked whenever the player's level changes.</summary>
        public event Action<int> LevelChanged;

        /// <summary>Invoked after level-up health handling. UI and VFX listeners can subscribe to this event.</summary>
        public event Action<int> LevelUp;

        /// <summary>
        /// Invoked after an enemy payout. Arguments: doubloons awarded, XP awarded.
        /// Fires once per award so a HUD toast can report what the kill was worth.
        /// </summary>
        public event Action<int, int> LootAwarded;

        private int restoredHealthBonus;

        private void Awake()
        {
            doubloons = Mathf.Max(0, startingDoubloons);
            FindHealthTargetOnThisObjectIfNeeded();
            RestoreFromSave();

            // Written to disk only at torches / boss kills (SaveSystem.Save). Dying reverts to that.
            SaveSystem.BeforeSave += CaptureToSave;
        }

        private void Start()
        {
            // Health.maxHealth is back at its Inspector value after a scene load, so re-apply the
            // max-health bonuses of the levels already earned. No LevelUp event: no banner/VFX replay.
            if (restoredHealthBonus > 0 && healthTarget is ILevelUpHealth levelUpHealth)
                levelUpHealth.IncreaseMaxHealthAndRestore(restoredHealthBonus);
            restoredHealthBonus = 0;
        }

        private void OnDestroy()
        {
            SaveSystem.BeforeSave -= CaptureToSave;
            // Carry unsaved values across a normal scene change — but not when the player died.
            if (SaveSystem.ShouldCaptureOnUnload) CaptureToSave(SaveSystem.Data);
        }

        private void RestoreFromSave()
        {
            ProgressionSaveData save = SaveSystem.Data.progression;
            if (!save.hasData)
                return;

            doubloons = Mathf.Max(0, save.doubloons);
            totalExperience = Mathf.Max(0, save.totalExperience);

            // Recompute the level from XP so tuning xpThresholds later never leaves a save inconsistent.
            currentLevel = 1;
            while (currentLevel < MaximumLevel && totalExperience >= xpThresholds[currentLevel - 1])
                currentLevel++;

            restoredHealthBonus = 0;
            for (int level = 2; level <= currentLevel; level++)
                restoredHealthBonus += HealthBonusForLevel(level);
        }

        private void CaptureToSave(SaveData data)
        {
            ProgressionSaveData save = data.progression;
            save.hasData = true;
            save.doubloons = doubloons;
            save.totalExperience = totalExperience;
            save.level = currentLevel;
        }

        /// <summary>Adds doubloons. Non-positive amounts are ignored.</summary>
        public void AddDoubloons(int amount)
        {
            if (amount <= 0)
                return;

            doubloons += amount;
            MoneyChanged?.Invoke(doubloons);
        }

        /// <summary>Adds cumulative XP and processes any levels earned.</summary>
        public void AddExperience(int amount)
        {
            if (amount <= 0)
                return;

            totalExperience += amount;

            // A large XP reward can cross more than one threshold, so use a loop.
            while (currentLevel < MaximumLevel && totalExperience >= xpThresholds[currentLevel - 1])
            {
                currentLevel++;
                ApplyLevelUpHealthBonus();
                LevelChanged?.Invoke(currentLevel);
                LevelUp?.Invoke(currentLevel);
            }

            ExperienceChanged?.Invoke(totalExperience, NextLevelXpThreshold);
        }

        /// <summary>Convenience method used by EnemyLoot to award both types of reward.</summary>
        public void AwardLoot(int moneyAmount, int experienceAmount)
        {
            int money = Mathf.Max(0, moneyAmount);
            int experience = Mathf.Max(0, experienceAmount);

            AddDoubloons(money);
            AddExperience(experience);

            if (money > 0 || experience > 0)
                LootAwarded?.Invoke(money, experience);
        }

        private void ApplyLevelUpHealthBonus()
        {
            if (healthTarget is ILevelUpHealth levelUpHealth)
            {
                levelUpHealth.IncreaseMaxHealthAndRestore(HealthBonusForLevel(currentLevel));
                return;
            }

            if (!hasWarnedAboutHealthTarget)
            {
                Debug.LogWarning(
                    $"{nameof(PlayerProgression)} on '{name}' leveled up, but no assigned component implements " +
                    $"{nameof(ILevelUpHealth)}. Assign your existing Health component and implement " +
                    $"IncreaseMaxHealthAndRestore(float amount).", this);
                hasWarnedAboutHealthTarget = true;
            }
        }

        /// <summary>
        /// Max health granted on reaching <paramref name="level"/>. Index 0 belongs to level 2,
        /// so the first level-up still pays the base amount while the capstone pays the most.
        /// Returns 0 for levels that pay no health, which lets UI report the exact figure
        /// instead of hard-coding it.
        /// </summary>
        public int HealthBonusForLevel(int level)
        {
            int index = level - 2;
            if (levelUpHealthBonus == null || index < 0 || index >= levelUpHealthBonus.Length)
                return 0;

            return Mathf.Max(0, levelUpHealthBonus[index]);
        }

        private void FindHealthTargetOnThisObjectIfNeeded()
        {
            if (healthTarget != null)
                return;

            // Convenience fallback when the existing Health component is on the same GameObject.
            foreach (MonoBehaviour component in GetComponents<MonoBehaviour>())
            {
                if (component is ILevelUpHealth)
                {
                    healthTarget = component;
                    return;
                }
            }
        }

        private void OnValidate()
        {
            startingDoubloons = Mathf.Max(0, startingDoubloons);

            if (xpThresholds == null)
                xpThresholds = new int[MaximumLevel - 1];

            int oldLength = xpThresholds.Length;
            if (oldLength != MaximumLevel - 1)
                Array.Resize(ref xpThresholds, MaximumLevel - 1);

            for (int i = 0; i < xpThresholds.Length; i++)
            {
                if (i >= oldLength || xpThresholds[i] < 1)
                    xpThresholds[i] = DefaultXpThresholds[i];
            }

            // Keep thresholds increasing, otherwise a higher level could require less total XP.
            for (int i = 1; i < xpThresholds.Length; i++)
                xpThresholds[i] = Mathf.Max(xpThresholds[i], xpThresholds[i - 1] + 1);

            // One health bonus per level that can be gained: levels 2 through MaximumLevel.
            if (levelUpHealthBonus == null)
                levelUpHealthBonus = new int[MaximumLevel - 1];

            int oldBonusLength = levelUpHealthBonus.Length;
            if (oldBonusLength != MaximumLevel - 1)
                Array.Resize(ref levelUpHealthBonus, MaximumLevel - 1);

            for (int i = 0; i < levelUpHealthBonus.Length; i++)
            {
                if (i >= oldBonusLength || levelUpHealthBonus[i] < 0)
                    levelUpHealthBonus[i] = DefaultLevelHealthBonuses[i];
            }
        }
    }
}
