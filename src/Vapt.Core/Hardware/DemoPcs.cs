namespace Vapt.Core.Hardware;

/// <summary>PCs de exemplo: os testes e a prévia (--pc, só na compilação de desenvolvimento) usam os mesmos.</summary>
public static class DemoPcs
{
    private const long Gb = 1024L * 1024 * 1024;
    private const int Nvidia = 0x10DE, Amd = 0x1002, Intel = 0x8086;

    public static IReadOnlyDictionary<string, RawHardware> All { get; } = new Dictionary<string, RawHardware>
    {
        ["amd"] = new(
            new([3], "ASUS", "PRIME B450M", "AMD"),
            [new("AMD Ryzen 5 5600G with Radeon Graphics", "AuthenticAMD", 6, 12, "AM4", 9)],
            new(4, [Dimm("DIMM_A2", 8, 26, 8, 3200), Dimm("DIMM_B2", 8, 26, 8, 3200)]),
            [new("AMD Radeon(TM) Graphics", Amd, 48, 0, 512L * 1024 * 1024, HasMonitor: false), new("NVIDIA GeForce RTX 3060", Nvidia, 1, 0, 12 * Gb, Watts: 170, Fans: 2)],
            [new(0, "Kingston NV2 1 TB", 4, 17, 931 * Gb, 0, ["C:"]), new(1, "Seagate BarraCuda 2 TB", 3, 11, 1863 * Gb, 0, ["D:"])],
            []),
        ["intel"] = new(
            new([3], "MSI", "MS-7D25", "INTEL"),
            [new("13th Gen Intel(R) Core(TM) i7-13700K", "GenuineIntel", 16, 24, "LGA1700", 9)],
            new(4, [Dimm("DIMM_A1", 8, 34, 8, 4800, 5600), Dimm("DIMM_A2", 8, 34, 8, 4800, 5600), Dimm("DIMM_B1", 8, 34, 8, 4800, 5600), Dimm("DIMM_B2", 8, 34, 8, 4800, 5600)]),
            [new("Intel(R) UHD Graphics 770", Intel, 0, 2, 128L * 1024 * 1024, HasMonitor: false), new("NVIDIA GeForce RTX 4070", Nvidia, 1, 0, 12 * Gb, Watts: 200, Fans: 3), new("NVIDIA GeForce GTX 1650", Nvidia, 5, 0, 4 * Gb, HasMonitor: false, Watts: 75, Fans: 1)],
            [new(0, "Samsung 990 PRO 1 TB", 4, 17, 931 * Gb, 0, ["C:"]), new(1, "WD Black SN850X 2 TB", 4, 17, 1863 * Gb, 0, ["E:"]), new(2, "Crucial MX500 500 GB", 4, 11, 465 * Gb, 0, ["D:"]), new(3, "WD Blue 4 TB", 3, 11, 3726 * Gb, 1, ["F:"])],
            []),
        ["gamer"] = new(
            new([10], "Acer", "Nitro 5", "GAMER"),
            [new("12th Gen Intel(R) Core(TM) i5-12450H", "GenuineIntel", 8, 12, "U3E1", 9)],
            new(2, [Dimm("Controller0-ChannelA-DIMM0", 8, 34, 12, 4800), Dimm("Controller1-ChannelB-DIMM0", 8, 34, 12, 4800)]),
            [new("Intel(R) UHD Graphics", Intel, 0, 2, 128L * 1024 * 1024), new("NVIDIA GeForce RTX 4050 Laptop GPU", Nvidia, 1, 0, 6 * Gb, HasMonitor: false)],
            [new(0, "Micron 2400 512 GB", 4, 17, 476 * Gb, 0, ["C:"])],
            [new(57000, 52440, 140)]),
        ["simples"] = new(
            new([10], "Lenovo", "IdeaPad 1", "SIMPLES"),
            [new("AMD Ryzen 5 7520U with Radeon Graphics", "AuthenticAMD", 4, 8, "FT6", 9)],
            new(0, [Dimm("Controller0-ChannelA", 4, 35, 0, 5500), Dimm("Controller0-ChannelB", 4, 35, 0, 5500)]),
            [new("AMD Radeon(TM) 610M", Amd, 4, 0, 512L * 1024 * 1024)],
            [new(0, "SSSTC CL4 256 GB", 4, 17, 238 * Gb, 0, ["C:"])],
            [new(42000, 32760, 410)]),
        ["mini"] = new(
            new([35], "Intel", "NUC", "MINI"),
            [new("Intel(R) N100", "GenuineIntel", 4, 4, "BGA1264", 9)],
            new(1, [Dimm("Controller0-ChannelA-DIMM0", 16, 34, 12, 4800)]),
            [new("Intel(R) UHD Graphics", Intel, 0, 2, 128L * 1024 * 1024)],
            [new(0, "SSD 512 GB", 0, 8, 476 * Gb, 0, ["C:", "D:"])],
            []),
        ["nobreak"] = new(
            new([3], "Gigabyte", "B550M", "NOBREAK"),
            [new("AMD Ryzen 7 5700X 8-Core Processor", "AuthenticAMD", 8, 16, "AM4", 9)],
            new(2, [Dimm("DIMM 0", 16, 26, 8, 3200), Dimm("DIMM 1", 16, 26, 8, 3200)]),
            [new("AMD Radeon RX 6600", Amd, 9, 0, 8 * Gb, Watts: 132)],
            [new(0, "SSD SATA 480 GB", 4, 11, 447 * Gb, 0, ["C:"]), new(1, "Pendrive", 0, 7, 57 * Gb, 0, ["E:"])],
            [new(0, 0, null)]),
        ["vm"] = new(
            new([1], "Microsoft Corporation", "Virtual Machine", "VM"),
            [new("AMD Ryzen 5 5600G with Radeon Graphics", "AuthenticAMD", 4, 4, "None", 9)],
            new(1, [Dimm("M0001", 8, 2, 2, 0)]),
            [],
            [new(0, "Msft Virtual Disk", 0, 10, 127 * Gb, 0, ["C:"])],
            []),
        ["arm"] = new(
            new([10], "Microsoft", "Surface", "ARM"),
            [new("Snapdragon(R) X Elite - X1E80100", "Qualcomm Technologies Inc", 12, 12, "CPU 0", 12)],
            new(0, [Dimm("Bank 0", 16, 35, 0, 8448)]),
            [new("Qualcomm(R) Adreno(TM) X1-85 GPU", 0x4D4F, 0, 0, 0)],
            [new(0, "SSD 512 GB", 4, 17, 476 * Gb, 0, ["C:"])],
            [new(54000, 53000, 12)]),
        ["cheio"] = new(
            new([7], "Supermicro", "X12", "CHEIO"),
            [new("Intel(R) Xeon(R) Gold 6330 CPU @ 2.00GHz", "GenuineIntel", 28, 56, "LGA4189", 9), new("Intel(R) Xeon(R) Gold 6330 CPU @ 2.00GHz", "GenuineIntel", 28, 56, "LGA4189", 9)],
            new(8, Enumerable.Range(0, 8).Select(i => Dimm("DIMM " + i, 32, 26, 8, 3200)).ToList()),
            Enumerable.Range(0, 5).Select(i => new RawGpu("NVIDIA GeForce RTX 4090", Nvidia, 10 + i, 0, 24 * Gb, Watts: 450, Fans: 3)).ToList(),
            [.. Enumerable.Range(0, 6).Select(i => new RawDisk(i, "Samsung SSD 990 PRO with Heatsink 4TB edição muito longa " + i, 4, 17, 3726 * Gb, 0, i == 0 ? ["C:"] : [])), .. Enumerable.Range(6, 6).Select(i => new RawDisk(i, "WD Red Pro", 3, 11, 14901 * Gb, 0, [(char)('D' + i) + ":"]))],
            []),
        ["vazio"] = new(new([2], "", "", "VAZIO"), [], new(0, []), [], [], []),
    };

    private static RawDimm Dimm(string locator, int gb, int type, int form, int mts, int rated = 0) =>
        new(locator, gb * Gb, type, form, rated > 0 ? rated : mts, mts, "Kingston");
}
