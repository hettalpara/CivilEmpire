using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using UnityEngine;

namespace CivilEmpire.Workers
{
    [Serializable]
    public sealed class WorkerContract
    {
        public string contractId;
        public string workerId;
        public string workerName;
        public WorkerProfession profession;
        public WorkerContractType contractType = WorkerContractType.Daily;
        public WorkerContractStatus status = WorkerContractStatus.Active;
        public string assignedPlotId = string.Empty;
        public int startDayIndex = 1;
        public int endDayIndex = 1;
        public string startDateUtc = string.Empty;
        public string endDateUtc = string.Empty;
        public double dailyWage = 280.0;
        public double totalContractValue = 280.0;
        public int renewCount;
        public int lastPaidDayIndex;

        public int DurationDays => Math.Max(1, endDayIndex - startDayIndex + 1);
    }

    [Serializable]
    public sealed class WagePaymentRecord
    {
        public string paymentId;
        public string workerId;
        public string workerName;
        public string contractId;
        public string plotId;
        public string periodKey;
        public double amount;
        public string paidUtc;
        public WorkerContractType contractType;
    }

    [Serializable]
    public sealed class WorkerAttendanceRecord
    {
        public string recordId;
        public string workerId;
        public string workerName;
        public string plotId;
        public string stageName;
        public string taskSummary;
        public float hoursWorked;
        public string timestampUtc;
    }

    [Serializable]
    public sealed class WorkerSystemSaveData
    {
        public const int CurrentSchemaVersion = 1;

        public int saveVersion = CurrentSchemaVersion;
        public string savedUtc = string.Empty;
        public int unlockedSlots = EconomyMath.BaseFreeWorkerSlots;
        public int currentDayIndex = 1;
        public List<WorkerProfile> hiredWorkers = new();
        public List<WorkerProfile> availablePool = new();
        public List<WorkerContract> contracts = new();
        public List<WagePaymentRecord> wageHistory = new();
        public List<string> settledPeriodKeys = new();
        public List<WorkerAttendanceRecord> attendanceHistory = new();
    }

    /// <summary>
    /// Versioned local persistence service for worker profiles, contracts, wages,
    /// attendance logs, assignments, and slot capacity.
    /// </summary>
    public sealed class WorkerSaveService
    {
        public const string DefaultSlotName = "civil_empire_workers";
        private readonly LocalSaveService _io = new();

        public bool Save(WorkerSystemSaveData data, string slotName = DefaultSlotName)
        {
            if (data == null) return false;
            data.saveVersion = WorkerSystemSaveData.CurrentSchemaVersion;
            data.savedUtc = DateTime.UtcNow.ToString("O");
            string json = JsonUtility.ToJson(data, true);
            _io.SaveJson(slotName, json);
            return true;
        }

        public bool TryLoad(out WorkerSystemSaveData data, string slotName = DefaultSlotName)
        {
            if (!_io.TryLoadJson(slotName, out string json) || string.IsNullOrEmpty(json))
            {
                data = new WorkerSystemSaveData();
                return false;
            }
            data = JsonUtility.FromJson<WorkerSystemSaveData>(json);
            if (data == null || data.saveVersion <= 0)
            {
                data = new WorkerSystemSaveData();
                return false;
            }
            data.hiredWorkers ??= new List<WorkerProfile>();
            data.availablePool ??= new List<WorkerProfile>();
            data.contracts ??= new List<WorkerContract>();
            data.wageHistory ??= new List<WagePaymentRecord>();
            data.settledPeriodKeys ??= new List<string>();
            data.attendanceHistory ??= new List<WorkerAttendanceRecord>();
            data.unlockedSlots = Mathf.Clamp(data.unlockedSlots, EconomyMath.BaseFreeWorkerSlots, EconomyMath.MaxWorkerSlots);
            data.currentDayIndex = Math.Max(1, data.currentDayIndex);
            return true;
        }

        public void Delete(string slotName = DefaultSlotName) => _io.DeleteSlot(slotName);
    }

    /// <summary>
    /// Shared metadata mapping all 10 worker professions to display names, visual character prefabs,
    /// hand tools, Animator work modes, and UI badge colors.
    /// </summary>
    public static class WorkerProfessionCatalog
    {
        public static string GetDisplayName(WorkerProfession prof) => prof switch
        {
            WorkerProfession.CivilEngineer => "Civil Engineer",
            WorkerProfession.SiteSupervisor => "Site Supervisor",
            WorkerProfession.Mason => "Mason",
            WorkerProfession.Carpenter => "Carpenter",
            WorkerProfession.SteelFixer => "Steel Fixer",
            WorkerProfession.Electrician => "Electrician",
            WorkerProfession.Plumber => "Plumber",
            WorkerProfession.Painter => "Painter",
            WorkerProfession.ExcavatorOperator => "Excavation Operator",
            WorkerProfession.GeneralLabourer => "General Labourer",
            _ => prof.ToString()
        };

        public static string GetCharacterResourcePath(WorkerProfession prof) => prof switch
        {
            WorkerProfession.CivilEngineer => "Workers/PFB_Worker_CivilEngineer",
            WorkerProfession.SiteSupervisor => "Workers/PFB_Worker_SiteSupervisor",
            WorkerProfession.Mason => "Workers/PFB_Worker_Mason",
            WorkerProfession.Carpenter => "Workers/PFB_Worker_Carpenter",
            WorkerProfession.Electrician => "Workers/PFB_Worker_Electrician",
            WorkerProfession.Plumber => "Workers/PFB_Worker_Plumber",
            WorkerProfession.SteelFixer => "Workers/PFB_Worker_Carpenter",
            WorkerProfession.Painter => "Workers/PFB_Worker_Mason",
            WorkerProfession.ExcavatorOperator => "Workers/PFB_Worker_SiteSupervisor",
            WorkerProfession.GeneralLabourer => "Characters/PFB_WorkerVisual",
            _ => "Characters/PFB_WorkerVisual"
        };

        public static string GetToolResourcePath(WorkerProfession prof) => prof switch
        {
            WorkerProfession.CivilEngineer => "Tools/PFB_Tool_Clipboard",
            WorkerProfession.SiteSupervisor => "Tools/PFB_Tool_Clipboard",
            WorkerProfession.Mason => "Tools/PFB_Tool_Trowel",
            WorkerProfession.Carpenter => "Tools/PFB_Tool_Hammer",
            WorkerProfession.SteelFixer => "Tools/PFB_Tool_Wrench",
            WorkerProfession.Electrician => "Tools/PFB_Tool_WireTester",
            WorkerProfession.Plumber => "Tools/PFB_Tool_Wrench",
            WorkerProfession.Painter => "Tools/PFB_Tool_PaintRoller",
            WorkerProfession.ExcavatorOperator => "Tools/PFB_Tool_Clipboard",
            WorkerProfession.GeneralLabourer => "Tools/PFB_Tool_Hammer",
            _ => "Tools/PFB_Tool_Hammer"
        };

        public static string GetToolDisplayName(WorkerProfession prof) => prof switch
        {
            WorkerProfession.CivilEngineer => "Blueprint Clipboard",
            WorkerProfession.SiteSupervisor => "Inspection Clipboard",
            WorkerProfession.Mason => "Masonry Trowel",
            WorkerProfession.Carpenter => "Framing Hammer",
            WorkerProfession.SteelFixer => "Rebar Bender Wrench",
            WorkerProfession.Electrician => "Voltage Multimeter",
            WorkerProfession.Plumber => "Pipe Wrench",
            WorkerProfession.Painter => "Paint Roller",
            WorkerProfession.ExcavatorOperator => "Machinery Radio Log",
            WorkerProfession.GeneralLabourer => "Site Hammer",
            _ => "Hand Tool"
        };

        public static int GetWorkAnimVariant(WorkerProfession prof) => prof switch
        {
            WorkerProfession.CivilEngineer => 1,
            WorkerProfession.SiteSupervisor => 1,
            WorkerProfession.Electrician => 1,
            WorkerProfession.ExcavatorOperator => 1,
            _ => 0 // hammering / troweling / painting motion
        };

        public static Color GetProfessionColor(WorkerProfession prof) => prof switch
        {
            WorkerProfession.CivilEngineer => new Color(0.24f, 0.52f, 0.85f),
            WorkerProfession.SiteSupervisor => new Color(0.92f, 0.50f, 0.14f),
            WorkerProfession.Mason => new Color(0.76f, 0.36f, 0.24f),
            WorkerProfession.Carpenter => new Color(0.72f, 0.52f, 0.24f),
            WorkerProfession.SteelFixer => new Color(0.50f, 0.58f, 0.68f),
            WorkerProfession.Electrician => new Color(0.88f, 0.72f, 0.14f),
            WorkerProfession.Plumber => new Color(0.18f, 0.68f, 0.64f),
            WorkerProfession.Painter => new Color(0.68f, 0.42f, 0.78f),
            WorkerProfession.ExcavatorOperator => new Color(0.86f, 0.62f, 0.12f),
            WorkerProfession.GeneralLabourer => new Color(0.42f, 0.56f, 0.44f),
            _ => new Color(0.45f, 0.48f, 0.52f)
        };
    }
}
