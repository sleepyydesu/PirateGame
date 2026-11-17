using UnityEngine;

/// <summary>
/// Shared, Inspector-editable slash profile. Assign one asset to several
/// SwordSlashRibbon / WeaponSlashTrail components so a look is tuned in one place.
/// </summary>
[CreateAssetMenu(menuName = "PirateGame/Slash Trail Profile", fileName = "SlashTrailProfile")]
public sealed class SlashTrailProfileAsset : ScriptableObject
{
    [SerializeField] SlashTrailProfile profile = SlashTrailProfile.PlayerDefault();

    public SlashTrailProfile Profile => profile;
}
