// Battle_ChangeMaterial: Battle 씬을 복제한 머티리얼 통일 작업용 전투 맵.
// 기존 Battle/Battle_Night 씬 판정에 이 씬을 추가할 때만 사용한다.
public static class BattleChangeMaterialScene
{
    public const string SceneName = "Battle_ChangeMaterial";
    public const string ScenePath = "Assets/Scenes/Battle_ChangeMaterial/Battle_ChangeMaterial.unity";

    public static bool IsScene(string sceneName) => sceneName == SceneName;
}
