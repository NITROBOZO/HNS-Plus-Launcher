using System.Numerics;
using WheelWizard.Features.Archives;
using WheelWizard.HnsPlus;

namespace WheelWizard.Test.Features.HnsPlus;

public class ModelShrinkerTests
{
    static ModelMesh Ball(int rings, int around)
    {
        var points = new List<Vector3>();
        var mesh = new ModelMesh { Place = c => points[c[ModelMesh.Position]] };
        int Point(int ring, int step)
        {
            float a = MathF.PI * ring / rings,
                b = 2 * MathF.PI * (step % around) / around;
            var p = new Vector3(MathF.Sin(a) * MathF.Cos(b), MathF.Cos(a), MathF.Sin(a) * MathF.Sin(b));
            int index = points.FindIndex(q => (q - p).Length() < 1e-4);
            if (index < 0)
                points.Add(p);
            var corner = Enumerable.Repeat(-1, ModelMesh.Attributes).ToArray();
            corner[ModelMesh.Position] = index < 0 ? points.Count - 1 : index;
            return mesh.Corner(corner);
        }
        for (int r = 0; r < rings; r++)
        for (int s = 0; s < around; s++)
        {
            int a = Point(r, s),
                b = Point(r, s + 1),
                c = Point(r + 1, s + 1),
                d = Point(r + 1, s);
            if (r > 0)
                mesh.Triangles.AddRange([a, b, c]);
            if (r < rings - 1)
                mesh.Triangles.AddRange([a, c, d]);
        }
        return mesh;
    }

    static double Volume(ModelMesh m)
    {
        double sum = 0;
        for (int i = 0; i < m.Triangles.Count; i += 3)
        {
            Vector3 P(int k) => m.Place(m.Corners[m.Triangles[i + k]]);
            sum += Vector3.Dot(P(0), Vector3.Cross(P(1), P(2))) / 6;
        }
        return sum;
    }

    [Fact]
    public void ReducedBallIsStillABall()
    {
        var mesh = Ball(20, 30);
        double before = Volume(mesh);
        mesh.Reduce(300);
        Assert.InRange(mesh.Triangles.Count / 3, 100, 300);
        Assert.InRange(Volume(mesh) / before, .93, 1.02);
        // No holes: every edge has a neighbour that goes the other way.
        var edges = new HashSet<(int, int)>();
        for (int i = 0; i < mesh.Triangles.Count; i++)
            Assert.True(edges.Add((mesh.Triangles[i], mesh.Triangles[i % 3 == 2 ? i - 2 : i + 1])));
        Assert.All(edges, e => Assert.Contains((e.Item2, e.Item1), edges));
    }

    [Fact]
    public void StripsHaveTheSameTriangles()
    {
        var mesh = Ball(9, 14);
        static (int, int, int) Turned(int a, int b, int c) =>
            a < b && a < c ? (a, b, c)
            : b < c ? (b, c, a)
            : (c, a, b);
        var want = mesh.Triangles.Chunk(3).Select(t => Turned(t[0], t[1], t[2])).Order().ToArray();
        var strips = mesh.Strips(out var single);
        var got = single.Chunk(3).Select(t => Turned(t[0], t[1], t[2])).ToList();
        foreach (var s in strips)
            for (int i = 0; i + 2 < s.Count; i++)
                got.Add(i % 2 == 0 ? Turned(s[i], s[i + 1], s[i + 2]) : Turned(s[i + 1], s[i], s[i + 2]));
        Assert.Equal(want, got.Order());
        Assert.True(strips.Sum(s => s.Count) + single.Count < want.Length * 2);
    }

    [Theory]
    [InlineData(4, 9)]
    [InlineData(5, 17)]
    [InlineData(6, 0)]
    [InlineData(14, 20)]
    public void TexturesKeepTheirPicture(int format, int most)
    {
        const int size = 32;
        var pixels = new byte[4 * size * size];
        for (int i = 0; i < size * size; i++)
            (pixels[4 * i], pixels[4 * i + 1], pixels[4 * i + 2], pixels[4 * i + 3]) = (
                (byte)(i % size * 8),
                (byte)(i / size * 8),
                90,
                255
            );
        var data = GxTexture.Encode(format, pixels, size, size);
        Assert.Equal(
            size
                * size
                * (
                    format == 14 ? 1
                    : format == 6 ? 8
                    : 4
                )
                / 2,
            data.Length
        );
        var back = GxTexture.Decode(data, 0, format, size, size);
        Assert.All(pixels.Zip(back), p => Assert.InRange(Math.Abs(p.First - p.Second), 0, most));
        var half = GxTexture.Resize(pixels, size, size, 16, 16);
        Assert.InRange(half[4 * 17], 16, 24);
        Assert.Equal(255, half[3]);
    }

    [Fact]
    public void OnlyCharacterModelsAreTouched()
    {
        Assert.All(
            new[] { "la_bike-bk.szs", "mdf_kart_blue-pc-6.szs", "bk.brres", "rs_menu.brres", "pc-6.brres" },
            n => Assert.True(ModelShrinker.Handles(n))
        );
        Assert.All(
            new[] { "course.szs", "Driver.szs", "bk-allkart.szs", "earth.szs", "driver_model.brres" },
            n => Assert.False(ModelShrinker.Handles(n))
        );
        var junk = new byte[600 * 1024];
        "bres"u8.CopyTo(junk);
        Assert.Null(ModelShrinker.Shrink("bk.brres", junk, new SzsArchiveDecoder()));
        Assert.Null(ModelShrinker.Shrink("la_bike-bk.szs", junk, new SzsArchiveDecoder()));
    }
}
