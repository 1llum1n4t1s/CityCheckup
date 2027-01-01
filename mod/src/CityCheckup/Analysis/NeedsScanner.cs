using System.Collections.Generic;
using CityCheckup.Core;
using Game.Agents;
using Game.Areas;
using Game.Buildings;
using Game.Citizens;
using Game.City;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Game.UI;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace CityCheckup.Analysis;

/// <summary>
/// 街づくりの助言の元になる、通勤・学校・住宅を数えて <see cref="CityNeeds"/> を作る（読み取り専用）。
/// </summary>
/// <remarks>
/// 学校の対象者と席の数え方は、ゲームの教育の情報ビュー（EducationInfoviewUISystem）にそろえる。
/// 違いは、Disabled の市民も数えること（<see cref="CityScanner"/> と同じ理由）と、大きな街では市民を間引いて推定すること。
/// メインスレッドでたどるため、市民は最大 <see cref="MaxSamples"/> 人ほどを等間隔に抜き出し、街の大きさで時間が延びないようにする。
/// </remarks>
internal sealed class NeedsScanner
{
    private const int MaxSamples = 20000;

    private readonly EntityManager m_EntityManager;
    private readonly EntityQuery m_Workers;
    private readonly EntityQuery m_Learners;
    private readonly EntityQuery m_Schools;
    private readonly EntityQuery m_Deathcare;
    private readonly EntityQuery m_EducationParameters;
    private readonly EntityQuery m_TimeData;
    private readonly SimulationSystem m_Simulation;
    private readonly CitySystem m_City;
    private readonly CountResidentialPropertySystem m_Housing;
    private readonly CityStatisticsSystem m_Statistics;
    private readonly NameSystem m_Names;
    private readonly Dictionary<Entity, string> m_DistrictNames = new();

    public NeedsScanner(World world, EntityQuery workers, EntityQuery learners, EntityQuery schools, EntityQuery deathcare, EntityQuery educationParameters, EntityQuery timeData)
    {
        m_EntityManager = world.EntityManager;
        m_Workers = workers;
        m_Learners = learners;
        m_Schools = schools;
        m_Deathcare = deathcare;
        m_EducationParameters = educationParameters;
        m_TimeData = timeData;
        m_Simulation = world.GetOrCreateSystemManaged<SimulationSystem>();
        m_City = world.GetOrCreateSystemManaged<CitySystem>();
        m_Housing = world.GetOrCreateSystemManaged<CountResidentialPropertySystem>();
        m_Statistics = world.GetOrCreateSystemManaged<CityStatisticsSystem>();
        m_Names = world.GetOrCreateSystemManaged<NameSystem>();
    }

    public static EntityQueryDesc WorkersDesc() => new()
    {
        All = new[] { ComponentType.ReadOnly<Citizen>(), ComponentType.ReadOnly<HouseholdMember>(), ComponentType.ReadOnly<Worker>() },
        None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
        Options = EntityQueryOptions.IncludeDisabledEntities,
    };

    public static EntityQueryDesc LearnersDesc() => new()
    {
        All = new[] { ComponentType.ReadOnly<Citizen>(), ComponentType.ReadOnly<HouseholdMember>() },
        None = new[] { ComponentType.ReadOnly<HasJobSeeker>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
        Options = EntityQueryOptions.IncludeDisabledEntities,
    };

    public static EntityQueryDesc SchoolsDesc() => new()
    {
        All = new[]
        {
            ComponentType.ReadOnly<Building>(),
            ComponentType.ReadOnly<Game.Buildings.School>(),
            ComponentType.ReadOnly<Game.Buildings.Student>(),
            ComponentType.ReadOnly<PrefabRef>(),
        },
        None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
    };

    public static EntityQueryDesc DeathcareDesc() => new()
    {
        All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Game.Buildings.DeathcareFacility>(), ComponentType.ReadOnly<PrefabRef>() },
        None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
    };

    public CityNeeds Scan()
    {
        // 地区の名前は途中で変えられるので、毎回引き直す。
        m_DistrictNames.Clear();
        var needs = new CityNeeds();
        ScanCommutes(needs);
        ScanSeats(needs);
        ScanLearners(needs);
        ScanDeathcare(needs);
        var homes = m_Housing.GetResidentialPropertyData().m_FreeProperties;
        needs.FreeHomes = (long)homes.x + homes.y + homes.z;
        return needs;
    }

    private static int Stride(int count) => math.max(1, (count + MaxSamples - 1) / MaxSamples);

    private void ScanCommutes(CityNeeds needs)
    {
        var em = m_EntityManager;
        using var citizens = m_Workers.ToComponentDataArray<Citizen>(Allocator.Temp);
        using var members = m_Workers.ToComponentDataArray<HouseholdMember>(Allocator.Temp);
        using var workers = m_Workers.ToComponentDataArray<Worker>(Allocator.Temp);
        var stride = Stride(workers.Length);
        for (var i = 0; i < workers.Length; i += stride)
        {
            // 市外からの通勤者は、市内に住まいが無い。
            if ((citizens[i].m_State & CitizenFlags.Commuter) != CitizenFlags.None
                || !IsResident(members[i].m_Household)
                || !TryPlace(em.GetComponentData<PropertyRenter>(members[i].m_Household).m_Property, out var home))
            {
                continue;
            }
            var workplace = workers[i].m_Workplace;
            if (workplace == Entity.Null || !em.Exists(workplace))
            {
                continue;
            }
            Place? work = null;
            if (!em.HasComponent<Game.Objects.OutsideConnection>(workplace))
            {
                // 会社なら借りている建物、公共施設なら職場そのものが建物。
                var building = em.HasComponent<PropertyRenter>(workplace) ? em.GetComponentData<PropertyRenter>(workplace).m_Property : workplace;
                if (!TryPlace(building, out var place))
                {
                    continue;
                }
                work = place;
            }
            needs.AddCommute(home, work, workers[i].m_LastCommuteTime, stride);
        }
    }

    private void ScanSeats(CityNeeds needs)
    {
        var em = m_EntityManager;
        using var schools = m_Schools.ToEntityArray(Allocator.Temp);
        foreach (var school in schools)
        {
            // 止まっている学校は席に数えない。
            if (EfficiencyOf(school) == 0f || !TryPlace(school, out var place))
            {
                continue;
            }
            // 増築した分の席も足した値。
            if (UpgradeUtils.TryGetCombinedComponent<SchoolData>(em, school, em.GetComponentData<PrefabRef>(school).m_Prefab, out var data))
            {
                needs.AddSchool(data.m_EducationLevel, data.m_StudentCapacity, place);
            }
        }
    }

    /// <summary>
    /// 火葬場の処理能力と霊柩車を数える。処理能力と 1 日に亡くなる人数は、ゲームの医療の情報ビュー（HealthcareInfoviewUISystem）と同じ値。
    /// </summary>
    private void ScanDeathcare(CityNeeds needs)
    {
        var em = m_EntityManager;
        needs.DeathsPerDay = m_Statistics.GetStatisticValue(StatisticType.DeathRate);
        using var facilities = m_Deathcare.ToEntityArray(Allocator.Temp);
        foreach (var facility in facilities)
        {
            var efficiency = EfficiencyOf(facility);
            if (efficiency == 0f
                || !TryPlace(facility, out var place)
                || !UpgradeUtils.TryGetCombinedComponent<DeathcareFacilityData>(em, facility, em.GetComponentData<PrefabRef>(facility).m_Prefab, out var data))
            {
                continue;
            }
            needs.Hearses += data.m_HearseCapacity;
            needs.HearsesInUse += HearsesInUse(facility);
            // 墓地は遺体を長く置く施設で、減らすと置き場所が減るので、減らす候補にも処理能力にも入れない。
            if (!data.m_LongTermStorage && data.m_ProcessingRate > 0f)
            {
                needs.AddCrematorium(efficiency * data.m_ProcessingRate, data.m_HearseCapacity, place);
            }
        }
    }

    private int HearsesInUse(Entity facility)
    {
        var em = m_EntityManager;
        if (!em.HasBuffer<OwnedVehicle>(facility))
        {
            return 0;
        }
        var count = 0;
        foreach (var owned in em.GetBuffer<OwnedVehicle>(facility, true))
        {
            if (em.HasComponent<Game.Vehicles.Hearse>(owned.m_Vehicle) && !em.HasComponent<ParkedCar>(owned.m_Vehicle))
            {
                count++;
            }
        }
        return count;
    }

    private float EfficiencyOf(Entity building) => m_EntityManager.HasBuffer<Efficiency>(building)
        ? BuildingUtils.GetEfficiency(m_EntityManager.GetBuffer<Efficiency>(building, true))
        : 1f;

    private void ScanLearners(CityNeeds needs)
    {
        var em = m_EntityManager;
        var city = m_City.City;
        if (!em.HasBuffer<CityModifier>(city) || m_EducationParameters.IsEmptyIgnoreFilter || m_TimeData.IsEmptyIgnoreFilter)
        {
            return;
        }
        var modifiers = em.GetBuffer<CityModifier>(city, true);
        var parameters = m_EducationParameters.GetSingleton<EducationParameterData>();
        var today = TimeSystem.GetDay(m_Simulation.frameIndex, m_TimeData.GetSingleton<TimeData>());
        using var entities = m_Learners.ToEntityArray(Allocator.Temp);
        using var citizens = m_Learners.ToComponentDataArray<Citizen>(Allocator.Temp);
        using var members = m_Learners.ToComponentDataArray<HouseholdMember>(Allocator.Temp);
        var stride = Stride(entities.Length);
        for (var i = 0; i < entities.Length; i += stride)
        {
            var household = members[i].m_Household;
            if (!IsResident(household) || CitizenUtils.IsDead(em, entities[i]))
            {
                continue;
            }
            if (em.HasComponent<Game.Citizens.Student>(entities[i]))
            {
                needs.AddStudent(em.GetComponentData<Game.Citizens.Student>(entities[i]).m_Level, stride);
                continue;
            }
            var citizen = citizens[i];
            var age = citizen.GetAge();
            var education = citizen.GetEducationLevel();
            var isPupil = age == CitizenAge.Child && today - citizen.m_BirthDay >= ApplyToSchoolSystem.kElementaryMinAgeInDays;
            var canGoHigh = age is CitizenAge.Teen or CitizenAge.Adult && education == 1;
            var canGoHigher = age is CitizenAge.Teen or CitizenAge.Adult && education == 2 && citizen.GetFailedEducationCount() < 3;
            if (!(isPupil || canGoHigh || canGoHigher)
                || !TryPlace(em.GetComponentData<PropertyRenter>(household).m_Property, out var home))
            {
                continue;
            }
            if (isPupil)
            {
                needs.AddWaiting(1, stride, home);
                continue;
            }
            var working = em.HasComponent<Worker>(entities[i]);
            var willingness = citizen.GetPseudoRandom(CitizenPseudoRandom.StudyWillingness).NextFloat();
            float Probability(int level) => ApplyToSchoolSystem.GetEnteringProbability(age, working, level, citizen.m_WellBeing, willingness, modifiers, ref parameters);
            if (canGoHigh)
            {
                needs.AddWaiting(2, stride * Probability(2), home);
                continue;
            }
            // 大学に進まなかった人がカレッジを目指す。
            var university = Probability(4);
            needs.AddWaiting(4, stride * university, home);
            needs.AddWaiting(3, stride * (1f - university) * Probability(3), home);
        }
    }

    /// <summary>市内の住宅に住んでいる世帯か（観光客・転入前・転出中・ホームレスを除く）。</summary>
    private bool IsResident(Entity household)
    {
        var em = m_EntityManager;
        return em.Exists(household)
            && em.HasComponent<Household>(household)
            && (em.GetComponentData<Household>(household).m_Flags & (HouseholdFlags.MovedIn | HouseholdFlags.Tourist)) == HouseholdFlags.MovedIn
            && !em.HasComponent<MovingAway>(household)
            && em.HasComponent<PropertyRenter>(household);
    }

    private bool TryPlace(Entity building, out Place place)
    {
        var em = m_EntityManager;
        place = default;
        if (building == Entity.Null || !em.Exists(building) || !em.HasComponent<Transform>(building))
        {
            return false;
        }
        var p = em.GetComponentData<Transform>(building).m_Position;
        var district = em.HasComponent<CurrentDistrict>(building) ? em.GetComponentData<CurrentDistrict>(building).m_District : Entity.Null;
        if (district == Entity.Null || !em.Exists(district))
        {
            place = new Place(0, null, p.x, p.y, p.z);
            return true;
        }
        if (!m_DistrictNames.TryGetValue(district, out var name))
        {
            m_DistrictNames[district] = name = m_Names.GetRenderedLabelName(district);
        }
        place = new Place(district.Index, name, p.x, p.y, p.z);
        return true;
    }
}
