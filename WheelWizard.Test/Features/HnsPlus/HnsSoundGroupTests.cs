using System.Buffers.Binary;
using System.Text;
using WheelWizard.Features.Patches;

namespace WheelWizard.Test.Features.HnsPlus;

public class HnsSoundGroupTests
{
    static byte[] Bank(string second)
    {
        byte[] bank = new byte[512];
        void Word(int p, int v) => BinaryPrimitives.WriteInt32BigEndian(bank.AsSpan(p), v);
        void Text(int p, string v) => Encoding.ASCII.GetBytes(v).CopyTo(bank, p);
        Text(0, "RSAR");
        Word(16, 32);
        Word(20, 96);
        Word(24, 128);
        Word(40, 8);
        Word(48, 1);
        Word(52, 20);
        Text(60, "GRP_VO_DS_CAN_NPC");
        Word(172, 184);
        Word(184, 1);
        Word(192, 200);
        Word(200, 0);
        Word(216, 400);
        Word(236, 248);
        Word(248, 2);
        Word(256, 280);
        Word(264, 304);
        Word(280, 652);
        Word(304, 35);
        Word(308, 32);
        Text(400, "RWSD");
        Text(432, second);
        return bank;
    }

    [Theory]
    [InlineData("GRP_VO_DS_CAN_NPC.brwsd", "RWSD", 652)]
    [InlineData("grp_vo_ds_can_npc.BRBNK", "RBNK", 35)]
    [InlineData("GRP_VO_DS_CAN_NPC.brseq", "RSEQ", 35)]
    public void NamedFilesMatchTypeAndId(string name, string magic, int id)
    {
        byte[] data = Encoding.ASCII.GetBytes(magic);
        var map = BrsarPatchConverter.ResolveFiles(Bank(id == 652 ? "RBNK" : magic), [(name, data)]);
        Assert.Same(data, map[id]);
    }

    [Fact]
    public void AmbiguousAndMismatchedFilesNeverOverwriteAnotherSound()
    {
        const string name = "GRP_VO_DS_CAN_NPC.brwsd";
        Assert.Throws<InvalidDataException>(() => BrsarPatchConverter.ResolveFiles(Bank("RWSD"), [(name, "RWSD"u8.ToArray())]));
        Assert.Throws<InvalidDataException>(() => BrsarPatchConverter.ResolveFiles(Bank("RSEQ"), [(name, "RBNK"u8.ToArray())]));
        Assert.Throws<InvalidDataException>(
            () => BrsarPatchConverter.ResolveFiles(Bank("RSEQ"), [("GRP_UNKNOWN.brwsd", "RWSD"u8.ToArray())])
        );
    }

    [Fact]
    public void NumberedAndNamedFilesKeepModPriority()
    {
        var last = "RWSDtest"u8.ToArray();
        var map = BrsarPatchConverter.ResolveFiles(
            Bank("RBNK"),
            [("GRP_VO_DS_CAN_NPC.brwsd", "RWSD"u8.ToArray()), ("[652] override.brwsd", last)]
        );
        Assert.Same(last, Assert.Single(map).Value);
    }

    [Fact]
    public void AlternateCostumeResolvesToBaseVoiceGroup()
    {
        Assert.True(LooseBrsarPatchFileName.TryGetNormalizedFileName("GRP_VO_PC-6_CAN_NPC.brwsd", out var name));
        Assert.Equal("GRP_VO_PC_CAN_NPC.brwsd", name);
    }

    [Fact]
    public void OptionalDiscBankIntegration()
    {
        var path = Environment.GetEnvironmentVariable("HNS_AUDIO_BANK");
        var folder = Environment.GetEnvironmentVariable("HNS_AUDIO_MOD");
        if (path == null || folder == null)
            return;
        var bank = System.IO.File.ReadAllBytes(path);
        var files = System
            .IO.Directory.GetFiles(folder, "*.brwsd", System.IO.SearchOption.AllDirectories)
            .Select(f => (System.IO.Path.GetFileName(f), System.IO.File.ReadAllBytes(f)))
            .ToList();
        Assert.NotEmpty(files);
        var errors = new List<string>();
        var ids = BrsarPatchConverter.ResolveFiles(bank, files, errors.Add);
        Assert.Empty(errors);
        Assert.Equal(files.Count, ids.Count);
        files.Add(("GRP_UNKNOWN.brwsd", new byte[4]));
        files.Add((files[0].Item1, new byte[4]));
        var filtered = BrsarPatchConverter.ResolveFiles(bank, files, errors.Add);
        Assert.Equal(2, errors.Count);
        Assert.Equal(ids.Count, filtered.Count);
        Assert.True(BrsarPatchConverter.ApplyFiles(bank, filtered).Length > bank.Length);
    }
}
