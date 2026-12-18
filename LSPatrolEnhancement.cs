
using System;
using System.IO;
using GTA;

public enum ThreatLevel
{
    Normal,
    Caution,
    High,
    Critical
}

public enum OfficerAction
{
    ContinuePatrol,
    Observe,
    RequestBackup,
    EmergencyResponse
}

public class SituationSnapshot
{
    public bool SuspiciousBehavior;
    public bool WeaponObserved;
    public bool WeaponPointedAtPerson;
    public bool ConfirmedViolence;
    public bool OfficerUnderAttack;
}

public class OfficerDecision
{
    public ThreatLevel Threat;
    public OfficerAction Action;
    public string Reason;
}

public static class PoliceIntelligence
{
    public static OfficerDecision Evaluate(SituationSnapshot s)
    {
        if (s.OfficerUnderAttack)
            return new OfficerDecision {
                Threat = ThreatLevel.Critical,
                Action = OfficerAction.EmergencyResponse,
                Reason = "Officer under attack"
            };

        if (s.ConfirmedViolence)
            return new OfficerDecision {
                Threat = ThreatLevel.Critical,
                Action = OfficerAction.EmergencyResponse,
                Reason = "Confirmed violence"
            };

        if (s.WeaponPointedAtPerson)
            return new OfficerDecision {
                Threat = ThreatLevel.High,
                Action = OfficerAction.RequestBackup,
                Reason = "Weapon pointed at person"
            };

        if (s.SuspiciousBehavior)
            return new OfficerDecision {
                Threat = ThreatLevel.Caution,
                Action = OfficerAction.Observe,
                Reason = "Suspicious behavior requires assessment"
            };

        return new OfficerDecision {
            Threat = ThreatLevel.Normal,
            Action = OfficerAction.ContinuePatrol,
            Reason = "No immediate threat detected"
        };
    }
}

public class LSPatrolEnhancement : Script
{
    private bool initialized = false;
    private string logPath;

    public LSPatrolEnhancement()
    {
        try
        {
            string baseDir = Path.GetDirectoryName(
                typeof(LSPatrolEnhancement).Assembly.Location);

            string logDir = Path.Combine(
                baseDir, "LSPatrolEnhancement");

            Directory.CreateDirectory(logDir);
            logPath = Path.Combine(logDir, "intelligence.log");

        }
        catch { }

        Tick += OnTick;
    }

    private void OnTick(object sender, EventArgs e)
    {
        if (initialized || Game.IsLoading) return;

        Ped player = Game.Player.Character;
        if (player == null || !player.Exists()) return;

        initialized = true;

        RunDecisionTests();

        GTA.UI.Notification.PostTicker(
            "~b~[LSPatrol Enhancement]~s~ Custom Police Intelligence initialized.",
            true
        );
    }

    private void RunDecisionTests()
    {
        Test("Innocent civilian", new SituationSnapshot());

        Test("Suspicious behaviour", new SituationSnapshot {
            SuspiciousBehavior = true
        });

        Test("Weapon visible but not threatening", new SituationSnapshot {
            WeaponObserved = true
        });

        Test("Weapon pointed at person", new SituationSnapshot {
            WeaponObserved = true,
            WeaponPointedAtPerson = true
        });

        Test("Confirmed violence", new SituationSnapshot {
            ConfirmedViolence = true
        });

        Test("Officer under attack", new SituationSnapshot {
            OfficerUnderAttack = true
        });
    }

    private void Test(string name, SituationSnapshot situation)
    {
        OfficerDecision result =
            PoliceIntelligence.Evaluate(situation);

        try
        {
            File.AppendAllText(
                logPath,
                DateTime.Now.ToString("HH:mm:ss") +
                " | " + name +
                " | Threat: " + result.Threat +
                " | Action: " + result.Action +
                " | " + result.Reason +
                Environment.NewLine
            );
        }
        catch { }
    }
}
