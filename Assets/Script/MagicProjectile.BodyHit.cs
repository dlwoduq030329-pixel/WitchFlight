using Fusion;
using UnityEngine;

// Presentation only: tells every client which player a fire/blade projectile struck, so the hit plays on the body.
public partial class MagicProjectile
{
    private static bool HasBodyHitVisual(MagicType magic) => magic == MagicType.Fire || magic == MagicType.Blade;

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_BodyHit(NetworkId victimId, Vector3 point, Vector3 direction, MagicType magic)
    {
        if (Runner == null || !Runner.TryFindObject(victimId, out NetworkObject hit) || hit == null) return;
        Player victim = hit.GetComponent<Player>();
        if (victim != null) MagicBodyHitVisual.Play(magic, victim, point, direction, VisionEmpowered);
    }
}
