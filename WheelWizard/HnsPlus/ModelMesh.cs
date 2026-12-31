using System.IO;
using System.Numerics;

namespace WheelWizard.HnsPlus;

// The triangles of one drawn part of a model. A corner is all a vertex has: the matrix
// it moves with and its places in the lists of positions, normals, colours and textures.
public sealed class ModelMesh
{
    public const int Attributes = 21; // as in GX: 0 matrix, 1-8 texture matrices, 9 position, 10 normal, 11-12 colours, 13-20 textures
    public const int Position = 9;
    public readonly List<int[]> Corners = [];
    public List<int> Triangles = []; // three corners each
    public required Func<int[], Vector3> Place; // where a corner is before the model moves

    readonly Dictionary<string, int> known = [];

    public int Corner(int[] values)
    {
        var key = string.Join(',', values);
        if (known.TryGetValue(key, out int index))
            return index;
        Corners.Add(values);
        return known[key] = Corners.Count - 1;
    }

    // Garland's error measure: the squared distance to the planes of all triangles so far.
    struct Quadric
    {
        double a,
            b,
            c,
            d,
            e,
            f,
            g,
            h,
            i,
            j;

        public void Plane(Vector3 n, Vector3 at, double weight)
        {
            double x = n.X,
                y = n.Y,
                z = n.Z,
                w = -(double)Vector3.Dot(n, at);
            a += weight * x * x;
            b += weight * x * y;
            c += weight * x * z;
            d += weight * x * w;
            e += weight * y * y;
            f += weight * y * z;
            g += weight * y * w;
            h += weight * z * z;
            i += weight * z * w;
            j += weight * w * w;
        }

        public void Add(in Quadric q)
        {
            a += q.a;
            b += q.b;
            c += q.c;
            d += q.d;
            e += q.e;
            f += q.f;
            g += q.g;
            h += q.h;
            i += q.i;
            j += q.j;
        }

        public readonly double At(Vector3 p)
        {
            double x = p.X,
                y = p.Y,
                z = p.Z;
            return Math.Max(0, a * x * x + e * y * y + h * z * z + 2 * (b * x * y + c * x * z + f * y * z + d * x + g * y + i * z) + j);
        }
    }

    // Moves points onto a neighbour, the least visible first, until few enough triangles are
    // left. No new corners are made, so weights and textures stay as the author made them.
    public void Reduce(int wanted)
    {
        // Points with the same place are one, whatever else they have.
        var points = new Dictionary<Vector3, int>();
        var places = new List<Vector3>();
        var pointOf = new int[Corners.Count];
        for (int n = 0; n < Corners.Count; n++)
        {
            var p = Place(Corners[n]);
            if (!points.TryGetValue(p, out pointOf[n]))
            {
                points[p] = pointOf[n] = places.Count;
                places.Add(p);
            }
        }
        var faces = new List<int[]>();
        for (int n = 0; n < Triangles.Count; n += 3)
        {
            int[] t = [Triangles[n], Triangles[n + 1], Triangles[n + 2]];
            if (pointOf[t[0]] != pointOf[t[1]] && pointOf[t[1]] != pointOf[t[2]] && pointOf[t[2]] != pointOf[t[0]])
                faces.Add(t);
        }
        int left = faces.Count;
        var alive = Enumerable.Repeat(true, left).ToArray();
        var around = new HashSet<int>[places.Count];
        for (int p = 0; p < places.Count; p++)
            around[p] = [];
        var error = new Quadric[places.Count];
        var edges = new Dictionary<(int, int), List<(int Face, int From, int To)>>();
        Vector3 Cross(int[] t) =>
            Vector3.Cross(places[pointOf[t[1]]] - places[pointOf[t[0]]], places[pointOf[t[2]]] - places[pointOf[t[0]]]);
        for (int f = 0; f < faces.Count; f++)
        {
            var t = faces[f];
            var normal = Cross(t);
            float area = normal.Length();
            for (int k = 0; k < 3; k++)
            {
                int p = pointOf[t[k]],
                    q = pointOf[t[(k + 1) % 3]];
                around[p].Add(f);
                if (area > 0)
                    error[p].Plane(normal / area, places[p], area);
                var key = p < q ? (p, q) : (q, p);
                if (!edges.TryGetValue(key, out var list))
                    edges[key] = list = [];
                list.Add((f, p < q ? t[k] : t[(k + 1) % 3], p < q ? t[(k + 1) % 3] : t[k]));
            }
        }
        // Open borders and seams of the texture hold their line.
        foreach (var ((p, q), list) in edges)
        {
            if (list.Count == 2 && list[0].From == list[1].From && list[0].To == list[1].To)
                continue;
            var along = places[q] - places[p];
            foreach (var (f, _, _) in list)
            {
                var side = Vector3.Cross(along, Cross(faces[f]));
                if (!(side.Length() > 0))
                    continue;
                side = Vector3.Normalize(side);
                double weight = along.LengthSquared() * (list.Count == 1 ? 8 : 2);
                error[p].Plane(side, places[p], weight);
                error[q].Plane(side, places[p], weight);
            }
        }

        // The corner each corner of p turns into on q, or nothing if there is one without.
        Dictionary<int, int>? Turn(int p, int q)
        {
            var turn = new Dictionary<int, int>();
            foreach (int f in around[p])
            {
                int from = -1,
                    to = -1;
                foreach (int c in faces[f])
                    if (pointOf[c] == p)
                        from = c;
                    else if (pointOf[c] == q)
                        to = c;
                if (to >= 0)
                    turn.TryAdd(from, to);
            }
            foreach (int f in around[p])
            foreach (int c in faces[f])
                if (pointOf[c] == p && !turn.ContainsKey(c))
                    return null;
            return turn;
        }
        bool Allowed(int p, int q)
        {
            HashSet<int> Near(int a) =>
                around[a].SelectMany(f => faces[f]).Select(c => pointOf[c]).Where(x => x != p && x != q).ToHashSet();
            int shared = around[p].Count(around[q].Contains);
            if (shared == 0 || Near(p).Intersect(Near(q)).Count() > shared)
                return false; // would fold the surface onto itself
            foreach (int f in around[p])
            {
                if (around[q].Contains(f))
                    continue;
                var before = Cross(faces[f]);
                var at = faces[f].Select(c => places[pointOf[c] == p ? q : pointOf[c]]).ToArray();
                var after = Vector3.Cross(at[1] - at[0], at[2] - at[0]);
                if (Vector3.Dot(before, after) <= .25f * before.Length() * after.Length())
                    return false;
            }
            return true;
        }
        var version = new int[places.Count];
        var queue = new PriorityQueue<(int P, int Q, int Age), double>();
        void Offer(int p, int q)
        {
            var sum = error[p];
            sum.Add(error[q]);
            double length = (places[p] - places[q]).LengthSquared();
            queue.Enqueue((p, q, version[p] + version[q]), sum.At(places[q]) + 1e-9 * length);
        }
        foreach (var (p, q) in edges.Keys)
        {
            Offer(p, q);
            Offer(q, p);
        }
        while (left > wanted && queue.TryDequeue(out var next, out _))
        {
            var (p, q, age) = next;
            if (
                around[p].Count == 0
                || around[q].Count == 0
                || age != version[p] + version[q]
                || !Allowed(p, q)
                || Turn(p, q) is not { } turn
            )
                continue;
            foreach (int f in around[p].ToArray())
            {
                if (around[q].Contains(f))
                {
                    alive[f] = false;
                    left--;
                    foreach (int c in faces[f])
                        around[pointOf[c]].Remove(f);
                    continue;
                }
                for (int k = 0; k < 3; k++)
                    if (pointOf[faces[f][k]] == p)
                        faces[f][k] = turn[faces[f][k]];
                around[q].Add(f);
            }
            around[p].Clear();
            error[q].Add(error[p]);
            version[q]++;
            foreach (int r in around[q].SelectMany(f => faces[f]).Select(c => pointOf[c]).Where(x => x != q).Distinct().ToArray())
            {
                Offer(q, r);
                Offer(r, q);
            }
        }
        Triangles = faces.Where((_, f) => alive[f]).SelectMany(t => t).ToList();
    }

    // Long strips need a third of the corners of single triangles.
    public List<List<int>> Strips(out List<int> single)
    {
        var edges = new Dictionary<(int, int), List<int>>(); // directed, so a neighbour has it the other way round
        int count = Triangles.Count / 3;
        for (int f = 0; f < count; f++)
        for (int k = 0; k < 3; k++)
        {
            var key = (Triangles[3 * f + k], Triangles[3 * f + (k + 1) % 3]);
            if (!edges.TryGetValue(key, out var list))
                edges[key] = list = [];
            list.Add(f);
        }
        var used = new bool[count];
        int Find(int from, int to, HashSet<int> own)
        {
            if (edges.TryGetValue((from, to), out var list))
                foreach (int f in list)
                    if (!used[f] && !own.Contains(f))
                        return f;
            return -1;
        }
        int Third(int f, int a, int b)
        {
            for (int k = 0; k < 3; k++)
                if (Triangles[3 * f + k] == a && Triangles[3 * f + (k + 1) % 3] == b)
                    return Triangles[3 * f + (k + 2) % 3];
            throw new InvalidDataException("Broken triangle strip.");
        }
        var strips = new List<List<int>>();
        single = [];
        for (int start = 0; start < count; start++)
        {
            if (used[start])
                continue;
            List<int> best = [];
            HashSet<int> taken = [];
            for (int turn = 0; turn < 3; turn++)
            {
                List<int> strip =
                [
                    Triangles[3 * start + turn],
                    Triangles[3 * start + (turn + 1) % 3],
                    Triangles[3 * start + (turn + 2) % 3],
                ];
                HashSet<int> own = [start];
                while (strip.Count < 60000)
                {
                    // Every second triangle of a strip is wound the other way.
                    int a = strip[^2],
                        b = strip[^1];
                    (int from, int to) = strip.Count % 2 == 1 ? (b, a) : (a, b);
                    int f = Find(from, to, own);
                    if (f < 0)
                        break;
                    strip.Add(Third(f, from, to));
                    own.Add(f);
                }
                if (own.Count > taken.Count)
                    (best, taken) = (strip, own);
            }
            foreach (int f in taken)
                used[f] = true;
            if (taken.Count == 1)
                single.AddRange(best);
            else
                strips.Add(best);
        }
        return strips;
    }
}
