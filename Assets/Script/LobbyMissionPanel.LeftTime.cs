using System;
using TMPro;
using UnityEngine;

// Remaining time until the daily (06:00 KST) and weekly (Monday 06:00 KST) mission resets.
// Uses the same period boundaries as MissionProgression.PeriodDay / PeriodWeek.
public sealed partial class LobbyMissionPanel
{
    [Header("남은 시간 표시")]
    [Tooltip("일간 미션 갱신까지 남은 시간을 '시:분:초 남음'으로 표시할 텍스트입니다. 비어 있으면 DayMissionButton/LeftTime을 찾아 씁니다.")]
    [SerializeField] private TMP_Text dayLeftTime;
    [Tooltip("주간 미션 갱신까지 남은 시간을 표시할 텍스트입니다. 1일보다 많이 남으면 '@일 남음', 1일 이하면 '시:분:초 남음'으로 표시합니다. 비어 있으면 WeekMissionButton/LeftTime을 찾아 씁니다.")]
    [SerializeField] private TMP_Text weekLeftTime;
    private long lastLeftTimeSecond = -1;

    private void Update()
    {
        DateTime now = DateTime.UtcNow;
        long second = now.Ticks / TimeSpan.TicksPerSecond;
        if (second == lastLeftTimeSecond) return;
        lastLeftTimeSecond = second;
        if (dayLeftTime == null) dayLeftTime = FindLeftTime("DayMissionButton/LeftTime");
        if (weekLeftTime == null) weekLeftTime = FindLeftTime("WeekMissionButton/LeftTime");
        if (dayLeftTime != null) dayLeftTime.text = Clock(NextDailyResetUtc(now) - now);
        if (weekLeftTime != null)
        {
            TimeSpan left = NextWeeklyResetUtc(now) - now;
            weekLeftTime.text = left.TotalDays > 1d ? $"{(int)left.TotalDays}일 남음" : Clock(left);
        }
    }

    private TMP_Text FindLeftTime(string path)
    {
        var child = transform.Find(path);
        return child != null ? child.GetComponent<TMP_Text>() : null;
    }

    private static string Clock(TimeSpan left)
    {
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        return $"{(int)left.TotalHours:00}:{left.Minutes:00}:{left.Seconds:00} 남음";
    }

    // PeriodDay/PeriodWeek return the KST-06:00 day as a date; that date's midnight is 21:00 UTC of the day before.
    public static DateTime NextDailyResetUtc(DateTime utc) => MissionProgression.PeriodDay(utc).AddDays(1).AddHours(-3);
    public static DateTime NextWeeklyResetUtc(DateTime utc) => MissionProgression.PeriodWeek(utc).AddDays(7).AddHours(-3);
}
