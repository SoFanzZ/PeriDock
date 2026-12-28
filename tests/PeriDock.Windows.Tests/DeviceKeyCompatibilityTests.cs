using System.Security.Cryptography;
using System.Text;
using PeriDock.Windows.Discovery;

namespace PeriDock.Windows.Tests;

public sealed class DeviceKeyCompatibilityTests
{
    private static string Original(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("PeriDock/v1/" + value)))[..32];

    [Theory]
    [InlineData("")]
    [InlineData(@"\\?\hid#vid_0123&pid_4567&col01#00#{4d1e55b2-f16f-11cf-88cb-001111000030}")]
    [InlineData("BTHLE#Dev_abcd1234ef00")]
    [InlineData("蓝牙耳机 🎧 左耳")]
    [InlineData("标识\0a\u0300ŧİáß")]
    public void WindowsKeysPreserveStoredV1Identifiers(string value)
    {
        Assert.Equal(Original(value), DeviceNames.OpaqueKey(value));
        Assert.Equal(Original(value.ToUpperInvariant()), DeviceNames.Key(value));
    }

    [Fact]
    public void BufferBoundariesAndIrregularUtf16KeepTheOriginalEncoding()
    {
        foreach (int size in new[] { 1, 48, 165, 166, 167, 498, 499, 500, 501, 512, 2048, 65536 })
        {
            foreach (string suffix in new[] { "", "\ud83d", "\udc00", "😀", "Ω🖱" })
            {
                foreach (char ch in new[] { 'z', '鍵' })
                {
                    string value = new string(ch, size) + suffix;
                    Assert.Equal(Original(value), DeviceNames.OpaqueKey(value));
                    Assert.Equal(Original(value.ToUpperInvariant()), DeviceNames.Key(value));
                }
            }
        }
    }

    [Theory]
    [InlineData(2, "mouse")]
    [InlineData(6, "KBD")]
    public void WakeAliasMatchesThePersistedHidKey(ushort usage, string suffix)
    {
        const string path = @"\\?\hid#vid_0123&pid_4567&col01#00#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        Assert.Equal(Original(path.ToUpperInvariant()), DeviceNames.InputSourceAlias(path + @"\" + suffix, 1, usage));
        Assert.Null(DeviceNames.InputSourceAlias(path + @"\" + suffix, 2, usage));
        Assert.Null(DeviceNames.InputSourceAlias(path, 1, usage));
    }

    [Fact]
    public void OpaquePartsRetainCaseWhileDiscoveryKeysKeepTheSameFold()
    {
        Assert.NotEqual(DeviceNames.OpaqueKey("ABC"), DeviceNames.OpaqueKey("Abc"));
        Assert.Equal(DeviceNames.Key("ABC"), DeviceNames.Key("Abc"));
        var id = Guid.Parse("1f230000-0000-4001-9900-00000000c2fe");
        Assert.Equal(Original(("container:" + id.ToString("D")).ToUpperInvariant()), DeviceNames.ContainerHint(id));
    }
}
