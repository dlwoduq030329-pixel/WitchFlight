using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

public partial class NetworkGameManager
{
    [Header("Battle map pool - ChangeMaterial")]
    [SerializeField, Tooltip("머티리얼 통일 작업용 Battle_ChangeMaterial 맵을 후보에 포함합니다. 기본값은 꺼짐이며, 꺼져 있으면 기존 맵 선택과 완전히 같습니다.")]
    private bool battleChangeMaterial;

    // 체크가 꺼져 있거나 빌드 목록에 없으면 -1을 돌려 기존 선택 로직을 그대로 사용한다.
    private int ChangeMaterialBattleSceneIndex()
    {
        if (!battleChangeMaterial) return -1;
        int index = SceneUtility.GetBuildIndexByScenePath(BattleChangeMaterialScene.ScenePath);
        if (index < 0)
            Debug.LogWarning("Battle_ChangeMaterial 씬이 빌드 목록에 없어 기존 전투 맵 후보만 사용합니다.", this);
        return index;
    }

    private int ChooseBattleSceneWithChangeMaterial(int nightIndex, int changeMaterialIndex)
    {
        var pool = new List<int>(3);
        if (battle) pool.Add(battleSceneIndex);
        if (nightIndex >= 0) pool.Add(nightIndex);
        pool.Add(changeMaterialIndex);
        return pool[Random.Range(0, pool.Count)];
    }

    // 클라이언트는 자신의 체크 값과 무관하게 호스트가 불러온 씬을 그대로 따른다.
    private static bool IsChangeMaterialBattleScene(int sceneIndex) =>
        sceneIndex >= 0 && sceneIndex == SceneUtility.GetBuildIndexByScenePath(BattleChangeMaterialScene.ScenePath);
}
