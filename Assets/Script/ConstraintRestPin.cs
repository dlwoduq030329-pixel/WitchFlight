using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;

// Character prefabs carry LookAt/Scale constraints whose sources are all missing. They only hold
// their bone at the "at rest" value, but Unity's ConstraintManager still re-sorts them every frame
// (about 0.17 ms per character). This applies the same at-rest value before any other LateUpdate,
// which runs right after the ConstraintManager stage, so the rendered pose is identical.
[DefaultExecutionOrder(-32000)]
[DisallowMultipleComponent]
public sealed class ConstraintRestPin : MonoBehaviour
{
    private readonly List<LookAtConstraint> lookAts = new();
    private readonly List<Quaternion> lookAtRest = new();
    private readonly List<ScaleConstraint> scales = new();
    private readonly List<Vector3> scaleRest = new();

    private void Awake()
    {
        foreach (LookAtConstraint constraint in GetComponentsInChildren<LookAtConstraint>(true))
        {
            // Only pin constraints whose output is the at-rest rotation: no live source and zero weight.
            if (constraint.weight > 0f || HasLiveSource(constraint)) continue;
            lookAts.Add(constraint);
            lookAtRest.Add(Quaternion.Euler(constraint.rotationAtRest));
        }
        foreach (ScaleConstraint constraint in GetComponentsInChildren<ScaleConstraint>(true))
        {
            if (HasLiveSource(constraint)) continue;
            scales.Add(constraint);
            scaleRest.Add(constraint.scaleAtRest);
        }
    }

    private static bool HasLiveSource(IConstraint constraint)
    {
        for (int i = 0; i < constraint.sourceCount; i++)
            if (constraint.GetSource(i).sourceTransform != null) return true;
        return false;
    }

    private void OnEnable() => SetConstraintsActive(false);
    private void OnDisable() => SetConstraintsActive(true);

    private void SetConstraintsActive(bool active)
    {
        foreach (LookAtConstraint constraint in lookAts) if (constraint != null) constraint.constraintActive = active;
        foreach (ScaleConstraint constraint in scales) if (constraint != null) constraint.constraintActive = active;
    }

    private void LateUpdate()
    {
        for (int i = 0; i < lookAts.Count; i++)
            if (lookAts[i] != null && lookAts[i].isActiveAndEnabled) lookAts[i].transform.localRotation = lookAtRest[i];
        for (int i = 0; i < scales.Count; i++)
            if (scales[i] != null && scales[i].isActiveAndEnabled) scales[i].transform.localScale = scaleRest[i];
    }
}
