using System.Collections.Generic;
using Game.Areas;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Routes;
using Game.Tools;
using Game.Vehicles;
using Unity.Entities;

namespace CityCheckup.Common;

/// <summary>
/// この mod が直接 Deleted を付ける物（起点）から、一緒に消える物をたどった結果。削除と「取り除いた後の予測」で同じ結果を使う。
/// </summary>
/// <remarks>
/// 起点だけに Deleted を付けると、ゲームが付属建物と施設の拡張に Deleted を付けるのは Modification2B（SubObjectSystem）で、
/// それらが持つエリアと道路を消す SubElementDeleteSystem（PostTool）はもう終わっている。同じフレームの終わりに付属建物と拡張が
/// 破棄されるので、エリアだけが持ち主なしで残る。採取・保管エリアの中にゲームが建てた建物（AreaSpawnSystem）も同じ順序になり、
/// 中間の付属物に付いた建物はゲームの連鎖からも漏れる。そのため <see cref="Attached"/> にも起点と同時に Deleted を付ける。
/// エリアと道路が消えるのは、持ち主に直接 Deleted を付けるときだけ。ゲームの連鎖で消える付属物が持つ分は残るので、たどらない。
/// </remarks>
internal sealed class RemovalCascade
{
    private readonly EntityManager m_EntityManager;

    // 起点と一緒に消える物。
    private readonly HashSet<Entity> m_Carried = new();

    // 直接 Deleted を付ける物（起点・付属物の子孫・付属建物と拡張）。
    private readonly HashSet<Entity> m_Direct = new();

    private readonly Stack<(Entity Entity, bool Direct, bool DeletesDescendants)> m_Stack = new();

    // 消えるかどうかが、つながる区間しだいの交点。
    private readonly List<Entity> m_PendingNodes = new();

    /// <param name="roots">直接 Deleted を付ける物。</param>
    public RemovalCascade(EntityManager entityManager, IEnumerable<RemovalRoot> roots)
    {
        m_EntityManager = entityManager;
        foreach (var root in roots)
        {
            m_Direct.Add(root.Entity);
            m_Stack.Push((root.Entity, true, root.DeletesDescendants));
        }
        do
        {
            while (m_Stack.Count > 0)
            {
                var (parent, direct, descendants) = m_Stack.Pop();
                if (direct)
                {
                    VisitAreas(parent);
                    VisitNets(parent);
                    VisitRoutes(parent);
                    VisitVehicles(parent);
                }
                VisitLanes(parent);
                VisitObjects(parent, descendants);
            }
            // 直接消す物が増えると、消える交点も増えるので、増えなくなるまで繰り返す。
            for (var i = m_PendingNodes.Count - 1; i >= 0; i--)
            {
                var node = m_PendingNodes[i];
                if (LosesAllEdges(node))
                {
                    m_PendingNodes.RemoveAt(i);
                    CarryAndFollow(node);
                }
            }
        }
        while (m_Stack.Count > 0);
    }

    /// <summary>起点と一緒に消える付属建物と施設の拡張。起点と同じコマンドバッファで Deleted を付ける。</summary>
    public HashSet<Entity> Attached { get; } = new();

    /// <summary>起点と一緒に消えるか。起点そのものは、別の起点に付いているときだけ true。</summary>
    public bool Carries(Entity e) => m_Carried.Contains(e);

    /// <summary>直接消すか、一緒に消えるか。</summary>
    public bool Removes(Entity e) => m_Direct.Contains(e) || Carries(e);

    private void VisitAreas(Entity parent)
    {
        var em = m_EntityManager;
        if (!em.HasBuffer<SubArea>(parent))
        {
            return;
        }
        var areas = em.GetBuffer<SubArea>(parent, isReadOnly: true);
        for (var i = 0; i < areas.Length; i++)
        {
            if (IsLive(areas[i].m_Area) && IsOwnedBy(areas[i].m_Area, parent))
            {
                CarryAndFollow(areas[i].m_Area);
            }
        }
    }

    // SubElementDeleteSystem は SubNet の区間を必ず消す。交点は、消えない区間の端になっていれば Owner を外して残す。
    private void VisitNets(Entity parent)
    {
        var em = m_EntityManager;
        if (!em.HasBuffer<SubNet>(parent))
        {
            return;
        }
        var nets = em.GetBuffer<SubNet>(parent, isReadOnly: true);
        for (var i = 0; i < nets.Length; i++)
        {
            var net = nets[i].m_SubNet;
            if (!IsLive(net))
            {
                continue;
            }
            if (em.HasBuffer<ConnectedEdge>(net))
            {
                m_PendingNodes.Add(net);
            }
            else
            {
                CarryAndFollow(net);
            }
        }
    }

    private bool LosesAllEdges(Entity node)
    {
        var em = m_EntityManager;
        var edges = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
        for (var i = 0; i < edges.Length; i++)
        {
            var edge = edges[i].m_Edge;
            if (!em.Exists(edge) || em.HasComponent<Deleted>(edge)
                || (em.HasComponent<Owner>(edge) && m_Direct.Contains(em.GetComponentData<Owner>(edge).m_Owner)))
            {
                continue;
            }
            var ends = em.GetComponentData<Edge>(edge);
            if (ends.m_Start == node || ends.m_End == node)
            {
                return false;
            }
        }
        return true;
    }

    // SubElementDeleteSystem が路線を消し、Game.Routes.ElementSystem がその路線の持つ地点と区間を消す。
    private void VisitRoutes(Entity parent)
    {
        var em = m_EntityManager;
        if (!em.HasBuffer<SubRoute>(parent))
        {
            return;
        }
        var routes = em.GetBuffer<SubRoute>(parent, isReadOnly: true);
        for (var i = 0; i < routes.Length; i++)
        {
            var route = routes[i].m_Route;
            if (!IsLive(route))
            {
                continue;
            }
            CarryAndFollow(route);
            if (em.HasBuffer<RouteWaypoint>(route))
            {
                var waypoints = em.GetBuffer<RouteWaypoint>(route, isReadOnly: true);
                for (var j = 0; j < waypoints.Length; j++)
                {
                    if (IsLive(waypoints[j].m_Waypoint) && IsOwnedBy(waypoints[j].m_Waypoint, route))
                    {
                        CarryAndFollow(waypoints[j].m_Waypoint);
                    }
                }
            }
            if (em.HasBuffer<RouteSegment>(route))
            {
                var segments = em.GetBuffer<RouteSegment>(route, isReadOnly: true);
                for (var j = 0; j < segments.Length; j++)
                {
                    if (IsLive(segments[j].m_Segment) && IsOwnedBy(segments[j].m_Segment, route))
                    {
                        CarryAndFollow(segments[j].m_Segment);
                    }
                }
            }
        }
    }

    // SubElementDeleteSystem は持っている車両を編成ごと消す（VehicleUtils.DeleteVehicle）。
    private void VisitVehicles(Entity parent)
    {
        var em = m_EntityManager;
        if (!em.HasBuffer<OwnedVehicle>(parent))
        {
            return;
        }
        var vehicles = em.GetBuffer<OwnedVehicle>(parent, isReadOnly: true);
        for (var i = 0; i < vehicles.Length; i++)
        {
            var vehicle = vehicles[i].m_Vehicle;
            if (!IsLive(vehicle))
            {
                continue;
            }
            if (em.HasBuffer<LayoutElement>(vehicle) && em.GetBuffer<LayoutElement>(vehicle, isReadOnly: true) is { Length: > 0 } layout)
            {
                for (var j = 0; j < layout.Length; j++)
                {
                    if (IsLive(layout[j].m_Vehicle))
                    {
                        CarryAndFollow(layout[j].m_Vehicle);
                    }
                }
            }
            else
            {
                CarryAndFollow(vehicle);
            }
        }
    }

    // LaneSystem と SecondaryLaneSystem が Deleted の持ち主のレーンを消す。除く持ち主も両者の照会と同じ。
    private void VisitLanes(Entity parent)
    {
        var em = m_EntityManager;
        if (!em.HasBuffer<Game.Net.SubLane>(parent) || em.HasComponent<Area>(parent)
            || em.HasComponent<Game.Net.OutsideConnection>(parent) || em.HasComponent<Game.Objects.OutsideConnection>(parent))
        {
            return;
        }
        var lanes = em.GetBuffer<Game.Net.SubLane>(parent, isReadOnly: true);
        for (var i = 0; i < lanes.Length; i++)
        {
            var lane = lanes[i].m_SubLane;
            if (IsLive(lane) && !(em.HasComponent<Game.Net.SecondaryLane>(lane) && em.HasComponent<Building>(parent)))
            {
                m_Carried.Add(lane);
            }
        }
    }

    private void VisitObjects(Entity parent, bool deletesDescendants)
    {
        var em = m_EntityManager;
        if (!em.HasBuffer<Game.Objects.SubObject>(parent))
        {
            return;
        }
        var children = em.GetBuffer<Game.Objects.SubObject>(parent, isReadOnly: true);
        for (var i = 0; i < children.Length; i++)
        {
            var child = children[i].m_SubObject;
            if (!IsLive(child) || !IsOwnedBy(child, parent))
            {
                continue;
            }
            var isNew = m_Carried.Add(child);
            // Secondary は SecondaryObjectSystem が持ち主の Deleted を見て片付ける。
            if (em.HasComponent<Game.Objects.Secondary>(child))
            {
                continue;
            }
            var attached = em.HasComponent<Building>(child) || em.HasComponent<ServiceUpgrade>(child);
            if (attached)
            {
                Attached.Add(child);
            }
            var direct = attached || deletesDescendants;
            // ゲームの連鎖で消えると見た物も、後から直接消す物になれば、エリアと道路まで進むためにたどり直す。
            if ((direct && m_Direct.Add(child)) || isNew)
            {
                m_Stack.Push((child, direct, deletesDescendants && !attached));
            }
        }
    }

    private void CarryAndFollow(Entity e)
    {
        if (m_Carried.Add(e))
        {
            m_Stack.Push((e, false, false));
        }
    }

    private bool IsLive(Entity e)
    {
        var em = m_EntityManager;
        return em.Exists(e) && !em.HasComponent<Deleted>(e) && !em.HasComponent<Temp>(e);
    }

    private bool IsOwnedBy(Entity child, Entity parent)
    {
        var em = m_EntityManager;
        return em.HasComponent<Owner>(child) && em.GetComponentData<Owner>(child).m_Owner == parent;
    }
}

/// <summary>直接 Deleted を付ける物 1 つ。</summary>
internal readonly struct RemovalRoot
{
    /// <param name="deletesDescendants">付属物の子孫にも、呼び出し側が直接 Deleted を付けるか（DlcScanner.CollectSubObjectTree）。</param>
    public RemovalRoot(Entity entity, bool deletesDescendants)
    {
        Entity = entity;
        DeletesDescendants = deletesDescendants;
    }

    public Entity Entity { get; }

    public bool DeletesDescendants { get; }
}
