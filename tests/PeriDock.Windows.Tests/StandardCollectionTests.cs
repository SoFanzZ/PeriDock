using System.Text.Json;
using PeriDock.Adapters.Hid;
using PeriDock.Core;
using PeriDock.Windows.Discovery;
using PeriDock.Windows.Transport;
using static PeriDock.Windows.Discovery.HidInventory;

namespace PeriDock.Windows.Tests;

public sealed class StandardCollectionTests
{
    private static readonly Collection Power = new(new string('A', 32), "USB Controls", "unused",
        new("b", 0x1234, 0x7654, 2, 1, 1, 6, 0, 0, 2) { BatteryFeature = new(3, 0, 8, 0, 100, false) },
        new string('B', 32), null, null);
    private static readonly Collection Body = Power with
    {
        Product = "Generic Keyboard", Info = Power.Info with
            { HandleKey = "a", Interface = 0, InputLength = 9, FeatureLength = 0, BatteryFeature = null }
    };

    [Theory]
    [InlineData(1, 2, DeviceKind.Mouse)]
    [InlineData(1, 4, DeviceKind.Gamepad)]
    [InlineData(1, 5, DeviceKind.Gamepad)]
    [InlineData(1, 6, DeviceKind.Keyboard)]
    [InlineData(1, 7, DeviceKind.Keyboard)]
    [InlineData(0x0b, 5, DeviceKind.Headset)]
    [InlineData(0x0c, 5, DeviceKind.Headset)]
    public void StandardFeatureAloneCanIdentifyADirectFunction(ushort page, ushort usage, DeviceKind expected)
    {
        var port = Power.Info with { Page = page, Usage = usage };
        var device = Assemble([Power with { Info = port }]);
        Assert.Equal(expected, device.Kind);
        Assert.True(device.StandardBatteryPreview);
        Assert.True(device.AutoReadCandidate);
        Assert.Null(StandardBatteryAdapter.Select(device)!.BatteryProductKey);
        foreach (var invalid in new[]
        {
            port with { FeatureLength = 1 }, port with { FeatureLength = 66 },
            port with { BatteryFeature = null }, port with { Page = 0x0c, Usage = 1 },
            port with { BatteryFeature = port.BatteryFeature! with { Maximum = 0 } }
        }) Assert.False(Assemble([Power with { Info = invalid }]).AutoReadCandidate);
    }

    [Theory]
    [InlineData(1, 2, DeviceKind.Mouse)]
    [InlineData(1, 4, DeviceKind.Gamepad)]
    [InlineData(1, 5, DeviceKind.Gamepad)]
    [InlineData(1, 6, DeviceKind.Keyboard)]
    [InlineData(1, 7, DeviceKind.Keyboard)]
    [InlineData(0x0b, 5, DeviceKind.Headset)]
    [InlineData(0x0c, 5, DeviceKind.Headset)]
    public void WindowsBatteryOnOneStatusOnlyFunctionNeedsNoFeatureProbe(ushort page, ushort usage, DeviceKind kind)
    {
        var node = Power with { BatteryPercent = 42, Charging = 1,
            Info = Power.Info with { Page = page, Usage = usage, BatteryFeature = null } };
        var consumer = node with { BatteryPercent = null, Charging = null,
            Info = node.Info with { HandleKey = "media", Page = 0x0c, Usage = 1 } };
        var device = Assemble([node, consumer]);
        Assert.Equal(kind, device.Kind);
        Assert.Equal(42, device.SystemPercent);
        Assert.True(device.SystemCharging);
        Assert.False(device.PreviewProtocol || device.AutoReadCandidate);
        Assert.Null(StandardBatteryAdapter.Select(device));
        Assert.Null(Assemble([node with { Product = "Wireless Dongle" }]).SystemPercent);
        Assert.Null(Assemble([node with { BatteryPercent = null }, consumer with { BatteryPercent = 42 }]).SystemPercent);
        Assert.Null(Assemble([node, consumer with { BatteryPercent = 42 }]).SystemPercent);
        Assert.Null(Assemble([node, node with { Info = node.Info with { HandleKey = "dup" } }]).SystemPercent);
        Assert.Null(Assemble([node with { BatteryPercent = 255 }]).SystemPercent);
    }

    [Fact]
    public void KnownVendorAndWindowsRoutesNeverAlsoSelectTheStandardFeature()
    {
        foreach (var profile in HidCatalog.Profiles.Where(p => p.Protocol is HidProtocol.NinjaStatus or HidProtocol.NinjaPower))
        {
            var shape = profile.Channel;
            var vendor = Power with { Product = profile.Products[0], Info = new("status", profile.Vid, profile.Pid, 1,
                shape.Interface ?? 1, shape.Page, shape.Usage, shape.Input ?? 0, shape.Output ?? 0, shape.Feature ?? 0) };
            var mouse = vendor with { Info = new HidInterface("mouse", profile.Vid, profile.Pid, 1, 0, 1, 2, 5, 0, 2)
                { BatteryFeature = new(3, 0, 7, 0, 100, true) } };
            var classified = Assemble([vendor, mouse]);
            Assert.Equal(profile.Link, classified.Link);
            Assert.False(classified.StandardBatteryPreview);
            Assert.Null(StandardBatteryAdapter.Select(classified));
            var withLevel = Assemble([mouse with { BatteryPercent = 57 }, vendor]);
            if (profile.Link == LinkKind.Cable)
            {
                Assert.False(withLevel.PreviewProtocol);
                Assert.Equal(57, withLevel.SystemPercent);
            }
            else Assert.Null(withLevel.SystemPercent);
            Assert.False(withLevel.StandardBatteryPreview);
            Assert.Null(StandardBatteryAdapter.Select(withLevel));
        }
    }

    [Fact]
    public void AnUnrelatedKeypadOrHeadphoneNeverAcquiresAnotherDevicesPercentage()
    {
        var keypad = Power with { Info = Power.Info with { Page = 1, Usage = 7 } };
        var headset = Power with { Info = Power.Info with { HandleKey = "c", Page = 0x0c, Usage = 5 } };
        Assert.False(Assemble([keypad, headset]).StandardBatteryPreview);
        Assert.False(Assemble([Body, headset]).StandardBatteryPreview);
        Assert.False(Assemble([keypad, Power with { Info = Power.Info with { HandleKey = "d" } }]).AutoReadCandidate);
        var wired = Assemble([keypad with { BatteryPercent = 70 }]);
        Assert.Equal(70, wired.SystemPercent);
        Assert.False(wired.PreviewProtocol);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadOnlyStandardCollectionRechecksItsOwnProductNotTheDisplayLabel(bool fallback)
    {
        var port = Power with { UsesBusName = fallback };
        var device = Assemble([Body, port]);
        Assert.Equal(Body.Product, device.Name);
        Assert.True(device.AutoReadCandidate);
        var feature = StandardBatteryAdapter.Select(device)!;
        Assert.NotNull(feature.BatteryProductKey);
        string? actual = fallback ? null : Power.Product.ToLowerInvariant();
        Assert.True(WindowsHid.ProductMatches(feature, device.Name, actual, true, (port.Product, port.ContainerHint)));
        if (fallback)
        {
            Assert.False(WindowsHid.ProductMatches(feature, device.Name, null, true));
            Assert.False(WindowsHid.ProductMatches(feature, device.Name, null, true, (port.Product, null)));
            Assert.False(WindowsHid.ProductMatches(feature, device.Name, null, true, (port.Product, new string('C', 32))));
            Assert.False(WindowsHid.ProductMatches(feature, device.Name, null, true, ("Other controls", port.ContainerHint)));
            Assert.False(WindowsHid.ProductMatches(feature, device.Name, port.Product, true));
        }
        Assert.False(WindowsHid.ProductMatches(feature, device.Name, device.Name, true));
        Assert.False(WindowsHid.ProductMatches(feature, device.Name, "Other controls", true));
        Assert.False(WindowsHid.ProductMatches(feature, device.Name, actual, false));
        Assert.True(WindowsHid.ProductMatches(feature, device.Name, device.Name, false));
        var diagnostic = JsonSerializer.Serialize(device);
        Assert.DoesNotContain(feature.BatteryProductKey, diagnostic);
        Assert.DoesNotContain(port.Product, diagnostic);
        Assert.DoesNotContain(port.Path, diagnostic);
    }

    [Fact]
    public void ReorderingHandlesNeverPromotesAControlsLabelOrChangesTheBatteryKey()
    {
        var before = Assemble([Body, Power]);
        var after = Assemble([Power, Body with { Info = Body.Info with { HandleKey = "c" } }]);
        Assert.Equal(Body.Product, after.Name);
        Assert.Equal(before.Kind, after.Kind);
        Assert.True(after.AutoReadCandidate);
        Assert.Equal(StandardBatteryAdapter.Select(before)!.BatteryProductKey,
            StandardBatteryAdapter.Select(after)!.BatteryProductKey);
        var changed = Assemble([Power with { Product = "Unfamiliar controller" }, Body]);
        Assert.NotEqual(StandardBatteryAdapter.Select(before)!.BatteryProductKey,
            StandardBatteryAdapter.Select(changed)!.BatteryProductKey);
    }

    [Fact]
    public void NonexistentInterfaceCannotConfirmAFallbackName()
    {
        // Local, deliberately nonexistent interface. No device list or data stream is opened.
        string path = @"\\?\hid#vid_0000&pid_0000#peridock_" + Guid.NewGuid().ToString("N") +
            "#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        var bus = NativeDevices.CurrentBusProduct(path);
        Assert.Null(bus.Name);
        Assert.Null(bus.Container);
        Assert.Null(FeatureProductKey(null, bus));
    }

    [Fact]
    public void ACompositeCannotLendAnotherFunctionsWindowsLevelOrChargingFlag()
    {
        var mouse = Power with { Product = "Mouse", BatteryPercent = 36, Charging = 1,
            Info = Power.Info with { Usage = 2, InputLength = 5, FeatureLength = 0, BatteryFeature = null } };
        var keyboard = Body with { BatteryPercent = 36, Charging = null };
        var shared = Power with { Info = Power.Info with { HandleKey = "c", Page = 0x0c, Usage = 1 },
            BatteryPercent = 36, Charging = 1 };
        var silent = mouse with { BatteryPercent = null, Charging = null };
        foreach (var group in new Collection[][] { [Body, mouse], [keyboard, mouse], [Body, silent, shared] })
        {
            var device = Assemble(group);
            Assert.Equal(DeviceKind.Keyboard, device.Kind);
            Assert.Null(device.SystemPercent);
            Assert.Null(device.SystemCharging);
            Assert.Equal(UsbBatteryProperty.Conflicting, device.UsbProperty);
            Assert.False(device.AutoReadCandidate);
        }
        var direct = Assemble([keyboard, silent]);
        Assert.Equal(36, direct.SystemPercent);
        Assert.Null(direct.SystemCharging);
        Assert.Equal(36, Assemble([Body, shared]).SystemPercent);
        Assert.True(Assemble([Body, shared]).SystemCharging);
    }

    [Fact]
    public void RadioAdapterNamesAloneCannotAuthorizeAStandardBatteryFeature()
    {
        foreach (var name in new[] { "2.4G USB Adapter", "2.4 GHz Adaptor", "无线适配器", "Transceiver" })
        {
            var adapter = Assemble([Power with { Product = name, BatteryPercent = 12, Charging = 1 }]);
            Assert.Equal(DeviceKind.Receiver, adapter.Kind);
            Assert.Null(adapter.SystemPercent);
            Assert.Null(adapter.SystemCharging);
            Assert.Equal(UsbMatch.Unknown, adapter.UsbMatch);
            Assert.False(Assemble([Power with { Product = name }]).StandardBatteryPreview);
        }
        Assert.True(Assemble([Power with { Product = "Wireless Keyboard" }]).AutoReadCandidate);
    }

    [Fact]
    public void ASecondKeyboardCannotLendItsWindowsPropertiesOrStandardFeature()
    {
        var other = Power with { Product = "Another Keyboard", Info = Power.Info with { InputLength = 9 } };
        var battery = other with { BatteryPercent = 28, Charging = 1 };
        foreach (var ports in new Collection[][]
        {
            [Body, other], [battery, Body], [Body with { BatteryPercent = 28 }, battery],
            [Body, Power with { Product = "Another Keyboard" }], [Body, Power with { Product = "2.4G USB Adapter" }]
        })
        {
            var mixed = Assemble(ports);
            Assert.Null(mixed.SystemPercent);
            Assert.Null(mixed.SystemCharging);
            Assert.False(mixed.AutoReadCandidate);
            Assert.False(mixed.StandardBatteryPreview);
            Assert.Null(StandardBatteryAdapter.Select(mixed));
        }
        var same = other with { Product = Body.Product.ToLowerInvariant() };
        Assert.True(Assemble([Body, same]).AutoReadCandidate);
        Assert.Equal(28, Assemble([Body, same with { BatteryPercent = 28 }]).SystemPercent);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(36)]
    public void CompositeOwnerIsUniqueWithoutALimitOnSiblingCount(int count)
    {
        var group = new List<Collection> { Body with { BatteryPercent = 0, Charging = 0 } };
        for (int i = 1; i < count; i++)
            group.Add(Body with { Info = Body.Info with { HandleKey = "part-" + i, Page = 0x0c, Usage = 1 } });
        var valid = Assemble(group);
        Assert.Equal(0, valid.SystemPercent);
        Assert.False(valid.SystemCharging);
        group[^1] = group[^1] with { Info = group[^1].Info with { HandleKey = Body.Info.HandleKey } };
        var collision = Assemble(group);
        Assert.True(collision.ConflictingUsbIdentity);
        Assert.Null(collision.Interfaces);
        Assert.Null(collision.SystemPercent);
        Assert.Null(collision.SystemCharging);
    }

    [Theory]
    [InlineData("bus")]
    [InlineData("container")]
    [InlineData("absent")]
    [InlineData("vid")]
    [InlineData("pid")]
    [InlineData("revision")]
    [InlineData("handle")]
    [InlineData("empty")]
    public void MixedPortSnapshotsCannotLendPropertiesOrFeatures(string change)
    {
        var port = change switch
        {
            "bus" => Power with { Bus = new string('C', 32) },
            "container" => Power with { ContainerHint = new string('C', 32) },
            "absent" => Power with { ContainerHint = null },
            "vid" => Power with { Info = Power.Info with { Vid = 7 } },
            "pid" => Power with { Info = Power.Info with { Pid = 19 } },
            "revision" => Power with { Info = Power.Info with { Revision = 9 } },
            "handle" => Power with { Info = Power.Info with { HandleKey = Body.Info.HandleKey } },
            _ => Power with { Info = Power.Info with { HandleKey = "" } }
        };
        foreach (var source in new[] { port, port with { BatteryPercent = 0, Charging = 1 } })
        foreach (var group in new Collection[][] { [Body, source], [source, Body] })
        {
            var endpoint = Assemble(group);
            Assert.Null(endpoint.SystemPercent);
            Assert.Null(endpoint.SystemCharging);
            Assert.True(endpoint.ConflictingUsbIdentity);
            Assert.False(endpoint.AutoReadCandidate || endpoint.PreviewProtocol);
            Assert.Null(StandardBatteryAdapter.Select(endpoint));
            Assert.Null(HidCatalog.Match(endpoint));
        }
        Assert.Equal(0, Assemble([Body, Power with { BatteryPercent = 0 }]).SystemPercent);
        Assert.True(Assemble([Body, Power]).AutoReadCandidate);
    }

    [Fact]
    public void ConflictsAndIncompleteIdentitiesCannotEnableUnattendedReads()
    {
        foreach (var other in new[]
        {
            Power with { Product = "Keyboard Dongle" }, Power with { Product = "键盘接收器" },
            Power with { Product = "" }, Power with { ContainerHint = null },
            Power with { Info = Power.Info with { Usage = 2 } },
            Power with { Info = Power.Info with { Revision = 3 } },
            Power with { BatteryPercent = 255 }
        }) Assert.False(Assemble([Body, other]).AutoReadCandidate);
        Assert.Null(Assemble([Body, Power with { Product = "2.4G Receiver", BatteryPercent = 95 }]).SystemPercent);
        var os = Assemble([Body, Power with { BatteryPercent = 0, Charging = 1 }]);
        Assert.Equal(0, os.SystemPercent);
        Assert.False(os.PreviewProtocol);
        var ambiguous = Assemble([Body with { BatteryPercent = 40 }, Power with { BatteryPercent = 50 }]);
        Assert.False(ambiguous.AutoReadCandidate);
        Assert.Null(ambiguous.SystemPercent);
        Assert.False(Assemble([Body, Power, Power with { Info = Power.Info with { HandleKey = "c" } }]).AutoReadCandidate);
    }
}
