using WheelWizard.HnsPlus;

namespace WheelWizard.Test.Features.HnsPlus;

public class HnsNandPathTests
{
    [Fact]
    public void FollowsGameConfigForAllFourSlots()
    {
        var root = Directory.CreateTempSubdirectory("HnsNandPath-").FullName;
        try
        {
            string exe = Path.Combine(root, "HNS-Plus.exe");
            string user = Directory.CreateDirectory(Path.Combine(root, "UserData")).FullName;
            string config = Path.Combine(user, "Config.toml");
            Assert.Equal(Path.Combine(user, "NAND"), SharedSkins.RuntimeNand(exe));
            File.WriteAllText(config, "[paths]\nnand_root = \"../Recomp/Nand\"\n");
            string redirected = Path.Combine(root, "Recomp", "Nand");
            Assert.Equal(redirected, SharedSkins.RuntimeNand(exe));
            File.WriteAllText(config, "[paths]\nnand_root = " + System.Text.Json.JsonSerializer.Serialize(redirected));
            var sync = new SharedSkins(null!, null!, null!);
            var cookie = (byte[])
                typeof(SharedSkins)
                    .GetField("cookie", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .GetValue(sync)!;
            var bytes = new byte[32];
            cookie.CopyTo(bytes, 0);
            string folder = Directory.CreateDirectory(Path.Combine(redirected, "title", "00010004", "524d4350", "data")).FullName;
            for (byte slot = 1; slot <= 4; slot++)
            {
                bytes[11] = slot;
                File.WriteAllBytes(Path.Combine(folder, "hnssync.dat"), bytes);
                Assert.Equal(slot, sync.ActiveSlot(SharedSkins.RuntimeNand(exe)));
                Assert.Equal(0, sync.ActiveSlot(Path.Combine(user, "NAND")));
            }
            bytes[11] = 0;
            "HNS2"u8.CopyTo(bytes.AsSpan(12));
            File.WriteAllBytes(Path.Combine(folder, "hnssync.dat"), bytes);
            Assert.Equal(0, sync.ActiveSlot(redirected));
            Assert.Equal(-1, sync.ActiveSlot(redirected, true));
            bytes[0] ^= 1;
            File.WriteAllBytes(Path.Combine(folder, "hnssync.dat"), bytes);
            Assert.Equal(0, sync.ActiveSlot(redirected, true));
            File.WriteAllText(config, "[paths]\nnand_root = \"\"\n");
            Assert.Equal(Path.Combine(user, "NAND"), SharedSkins.RuntimeNand(exe));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
