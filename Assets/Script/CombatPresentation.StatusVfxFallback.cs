// Characters whose CombatPresentation is added at runtime (training GhostBot prefabs have none) start with empty
// status VFX slots. They borrow the bindings authored on a regular character (ChPrefab) so status auras such as the
// freeze aura appear on them too. Presentation only; no prefab is edited.
public sealed partial class CombatPresentation
{
    private static StatusEffectVfxBinding[] statusVfxTemplate;
    private bool statusVfxAuthored;

    private void RegisterStatusVfxTemplate()
    {
        statusVfxAuthored = false;
        if (statusEffectVfxViews == null) return;
        foreach (StatusEffectVfxBinding view in statusEffectVfxViews)
            if (view != null && view.vfxPrefab != null) { statusVfxAuthored = true; break; }
        if (statusVfxAuthored) statusVfxTemplate = statusEffectVfxViews;
    }

    private void AdoptStatusVfxTemplate()
    {
        if (statusVfxTemplate == null) return;
        statusVfxAuthored = true;
        ClearStatusEffectVfx();
        var copy = new StatusEffectVfxBinding[statusVfxTemplate.Length];
        for (int i = 0; i < copy.Length; i++)
        {
            StatusEffectVfxBinding source = statusVfxTemplate[i];
            if (source == null) continue;
            // The template's anchor belongs to another character; this one uses its own transform.
            copy[i] = new StatusEffectVfxBinding
            {
                status = source.status, vfxPrefab = source.vfxPrefab, anchor = null,
                localOffset = source.localOffset, localEulerAngles = source.localEulerAngles, scale = source.scale
            };
        }
        statusEffectVfxViews = copy;
    }
}
