using System;

namespace CivilEmpire.Core
{
    public enum PlayerRole
    {
        OwnerEngineer = 0,
        Worker = 1
    }

    public enum GameModeType
    {
        Career = 0,
        Multiplayer = 1,
        FreeBuild = 2
    }

    public enum ZoneType
    {
        Residential = 0,
        Commercial = 1,
        Industrial = 2,
        Agricultural = 3,
        MixedUse = 4
    }

    public enum PlotOwnershipStatus
    {
        Available = 0,
        Owned = 1,
        Reserved = 2,
        Unavailable = 3
    }

    public enum ConstructionStageType
    {
        Excavation = 0,
        Foundation = 1,
        SteelReinforcement = 2,
        Columns = 3,
        Beams = 4,
        Brickwork = 5,
        Slabs = 6,
        Plumbing = 7,
        ElectricalWork = 8,
        Finishing = 9
    }

    public enum ConstructionLifecycleStage
    {
        SitePreparation = 0,
        Excavation = 1,
        Foundation = 2,
        StructuralFramework = 3,
        Brickwork = 4,
        Roofing = 5,
        ElectricalAndPlumbing = 6,
        Plastering = 7,
        Finishing = 8,
        InspectionAndCompletion = 9
    }

    public enum ConstructionProjectStatus
    {
        NotStarted = 0,
        Active = 1,
        Paused = 2,
        BlockedByInspection = 3,
        BlockedBySafety = 4,
        BlockedByMaterials = 5,
        Completed = 6
    }

    public enum MaterialType
    {
        Cement = 0,
        Sand = 1,
        Aggregate = 2,
        Steel = 3,
        Bricks = 4,
        Wood = 5,
        Glass = 6,
        Tiles = 7,
        Pipes = 8,
        Wires = 9,
        Paint = 10,
        Concrete = 11
    }

    public enum WorkerProfession
    {
        ExcavatorOperator = 0,
        SteelFixer = 1,
        Mason = 2,
        Carpenter = 3,
        Plumber = 4,
        Electrician = 5,
        Painter = 6,
        SiteSupervisor = 7,
        CivilEngineer = 8,
        GeneralLabourer = 9
    }

    public enum WorkerEmploymentStatus
    {
        Available = 0,
        HiredIdle = 1,
        Assigned = 2,
        PausedOnSite = 3,
        Dismissed = 4
    }

    public enum WorkerContractType
    {
        Daily = 0,
        Weekly = 1,
        ProjectBased = 2
    }

    public enum WorkerContractStatus
    {
        Active = 0,
        Completed = 1,
        Terminated = 2,
        Expired = 3
    }

    public enum VehicleType
    {
        Excavator = 0,
        ConcreteMixer = 1,
        DumpTruck = 2,
        TowerCrane = 3,
        Bulldozer = 4,
        Forklift = 5,
        RoadRoller = 6,
        WaterTanker = 7,
        ScaffoldingRig = 8,
        Generator = 9
    }

    public enum MaterialCategory
    {
        BindersAndConcrete = 0,
        Aggregates = 1,
        StructuralMetals = 2,
        Masonry = 3,
        TimberAndBoards = 4,
        GlazingAndAluminium = 5,
        FlooringAndTiles = 6,
        Electrical = 7,
        Plumbing = 8,
        FinishingPaints = 9
    }

    public enum MaterialQualityGrade
    {
        Economy = 0,
        Standard = 1,
        Premium = 2
    }

    public enum MarketplaceOrderStatus
    {
        Cart = 0,
        Pending = 1,
        Confirmed = 2,
        Preparing = 3,
        Dispatched = 4,
        InTransit = 5,
        Delivered = 6,
        Cancelled = 7
    }

    public enum DeliveryVehicleClass
    {
        SmallPickupTruck = 0,
        MediumCargoTruck = 1,
        HeavyConstructionTruck = 2,
        ConcreteMixerTruck = 3,
        FlatbedSteelTransporter = 4
    }

    public enum EquipmentConditionState
    {
        Optimal = 0,
        Good = 1,
        NeedsMaintenance = 2,
        UnderRepair = 3
    }

    public enum LoanProductType
    {
        LandPurchaseLoan = 0,
        ConstructionLoan = 1,
        EquipmentLoan = 2,
        BusinessExpansionLoan = 3,
        EmergencyWorkingCapitalLoan = 4
    }

    public enum LoanApplicationStatus
    {
        Submitted = 0,
        UnderReview = 1,
        Approved = 2,
        Rejected = 3,
        Disbursed = 4
    }

    public enum LoanStatus
    {
        Active = 0,
        GracePeriod = 1,
        Delinquent = 2,
        Defaulted = 3,
        ClosedEarly = 4,
        ClosedPaidOff = 5
    }

    public enum BankNpcRole
    {
        Receptionist = 0,
        LoanOfficer = 1,
        BankManager = 2,
        Cashier = 3
    }

    public enum FinancialDateFilter
    {
        Today = 0,
        ThisWeek = 1,
        ThisMonth = 2,
        ThisYear = 3,
        CustomRange = 4
    }

    public enum PermitApplicationStatus
    {
        Draft = 0,
        Submitted = 1,
        UnderReview = 2,
        RevisionRequired = 3,
        Approved = 4,
        Rejected = 5,
        Expired = 6
    }

    public enum GovernmentOfficerRole
    {
        CityPlanningOfficer = 0,
        BuildingInspector = 1,
        ZoningOfficer = 2,
        FireSafetyInspector = 3,
        EnvironmentalOfficer = 4,
        MunicipalOfficer = 5
    }

    public enum ConstructionCheckpointType
    {
        SitePreparationInspection = 0,
        FoundationInspection = 1,
        ReinforcementInspection = 2,
        StructuralInspection = 3,
        ElectricalAndPlumbingInspection = 4,
        FireSafetyInspection = 5,
        FinalCompletionInspection = 6
    }

    public enum CheckpointOutcome
    {
        Pending = 0,
        Passed = 1,
        CorrectionsRequested = 2,
        Failed = 3
    }

    public enum GovernmentViolationCategory
    {
        NoPermit = 0,
        UnauthorizedExtraFloors = 1,
        SetbackViolation = 2,
        MissingSafetyEquipment = 3,
        FailedInspection = 4,
        UnauthorizedDesignChange = 5
    }

    public enum GraphicsTier
    {
        Low = 0,
        Medium = 1,
        High = 2,
        Ultra = 3
    }

    public enum CameraViewMode
    {
        ThirdPerson = 0,
        FirstPerson = 1,
        FreeCamera = 2
    }

    public enum WeatherType
    {
        Clear = 0,
        Overcast = 1,
        Rain = 2,
        Foggy = 3
    }

    public enum PermitStatus
    {
        NotApplied = 0,
        PendingReview = 1,
        Approved = 2,
        Rejected = 3
    }

    public enum InspectionStatus
    {
        None = 0,
        StructuralPending = 1,
        StructuralPassed = 2,
        FinalPending = 3,
        OccupancyCertified = 4,
        Failed = 5
    }

    public enum CompanyTier
    {
        SoloContractor = 0,
        LocalBuilder = 1,
        RegionalDeveloper = 2,
        CivilEmpireConglomerate = 3
    }
}
