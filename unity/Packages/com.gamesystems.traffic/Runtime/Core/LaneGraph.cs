using System.Collections.Generic;

namespace GameSystems.Traffic
{
    /// <summary>A point on the ground plane (JS world frame: x, z; y only where the graph carries heights).</summary>
    public struct GraphPoint
    {
        public double X, Z, Y;
        public bool HasY;

        public GraphPoint(double x, double z) { X = x; Z = z; Y = 0; HasY = false; }
        public GraphPoint(double x, double z, double y) { X = x; Z = z; Y = y; HasY = true; }
        public override string ToString() => HasY ? $"({X}, {Y}, {Z})" : $"({X}, {Z})";
    }

    /// <summary>A lane-graph node: where a lane starts or ends (at an intersection's boundary).</summary>
    public sealed class LaneNode
    {
        public string Id, Intersection;
        public double X, Z;
    }

    /// <summary>
    /// A junction as the lane graph states it. <c>Mode</c> null means "derive it": four incoming lanes signal, three stop, else yield
    /// (the legacy grid). The real-profile graph (GameSystems world-layout buildLaneNetwork) names it.
    /// </summary>
    public sealed class LaneIntersection
    {
        public string Id, Mode;
        public double X, Z;
        public List<string> Incoming = new List<string>(), Outgoing = new List<string>();
    }

    /// <summary>
    /// A raw lane-graph edge, the shape OpenCity's city generators write and the browser traffic system reads (both kinds share it):
    /// a lane (kind "lane") runs from node to node; a connector (kind "connector") crosses an intersection from a lane's end node to the
    /// next lane's start node. Optional fields are null when the JS object lacks them.
    /// </summary>
    public sealed class LaneEdge
    {
        public string Id, Kind, From, To;
        public double SpeedLimit;
        /// <summary>Unit direction of travel (lanes): [dx, dz].</summary>
        public double DirectionX, DirectionZ;
        /// <summary>The lane's own polyline (real-profile lanes). Lanes without one run straight between their nodes.</summary>
        public List<GraphPoint> Path;
        public string Class, District, Axis, Type, Neighbor, Street, Link;
        public int? LaneIndex, Lanes, Sign;
        public List<string> Next;
        // connectors
        public string Intersection, Turn;
        public bool UTurn;
        public int? FromLane, ToLane;
        public double? LaneShift;
        public GraphPoint? Control;
    }

    /// <summary>The lane graph (city.laneGraph in the browser build; the U1 city export's graph.json carries the same edges).</summary>
    public sealed class LaneGraph
    {
        public List<LaneNode> Nodes = new List<LaneNode>();
        public List<LaneIntersection> Intersections = new List<LaneIntersection>();
        public List<LaneEdge> Edges = new List<LaneEdge>();
    }
}
