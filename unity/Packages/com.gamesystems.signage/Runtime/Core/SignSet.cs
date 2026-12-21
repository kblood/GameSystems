using System;
using System.Collections.Generic;

namespace GameSystems.Signage
{
    /// <summary>One lettered board from the data: what it says, the board, and a point inside its building.</summary>
    public sealed class SignEntry
    {
        public string Id, Kind, Text, Colour, Site;
        public SignBoard Board;
        public double InsideX, InsideZ;

        /// <summary>The face the lettering goes on (away from the inside point).</summary>
        public SignFace Face(double lift = SignPlacement.Lift) => SignPlacement.Face(Board, InsideX, InsideZ, lift);
    }

    /// <summary>
    /// A list of lettered boards (a signs file: { "schema", "signs": [ { "id", "kind", "text", "colour", "site", "box": { x, y, z,
    /// width, height, depth, yaw }, "inside": [x, z] } ] }, city frame). Keys it does not know are ignored.
    /// </summary>
    public static class SignSet
    {
        public static List<SignEntry> Parse(string json, string schema = null)
        {
            var root = SignJson.Obj(SignJson.Parse(json), "signs file");
            if (schema != null && SignJson.Str(root, "schema") != schema) throw new FormatException($"signs file: schema is not {schema}");
            var list = new List<SignEntry>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var s in SignJson.Arr(root, "signs"))
            {
                var o = SignJson.Obj(s, "sign");
                var box = SignJson.Obj(o.TryGetValue("box", out var b) ? b : null, "sign box");
                var inside = SignJson.Nums(o.TryGetValue("inside", out var i) ? i : null, 2, "inside");
                var e = new SignEntry
                {
                    Id = SignJson.Str(o, "id"),
                    Kind = SignJson.Str(o, "kind", ""),
                    Text = SignJson.Str(o, "text"),
                    Colour = SignJson.Str(o, "colour", null),
                    Site = SignJson.Str(o, "site", null),
                    Board = new SignBoard(SignJson.Num(box, "x"), SignJson.Num(box, "y"), SignJson.Num(box, "z"),
                        SignJson.Num(box, "width"), SignJson.Num(box, "height"), SignJson.Num(box, "depth"), SignJson.Num(box, "yaw", 0)),
                    InsideX = inside[0],
                    InsideZ = inside[1],
                };
                if (e.Board.Width <= 0 || e.Board.Height <= 0) throw new FormatException($"signs file: {e.Id} has an empty board");
                if (!ids.Add(e.Id)) throw new FormatException($"signs file: duplicate id {e.Id}");
                list.Add(e);
            }
            return list;
        }
    }
}
