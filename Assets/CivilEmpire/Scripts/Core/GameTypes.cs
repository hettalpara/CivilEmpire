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
        Paint = 10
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
        SiteSupervisor = 7
    }

    public enum VehicleType
    {
        Excavator = 0,
        ConcreteMixer = 1,
        DumpTruck = 2,
        TowerCrane = 3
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
