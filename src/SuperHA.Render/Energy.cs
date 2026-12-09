using System.Text.Json;
using SuperHA.Core.HomeAssistant;

namespace SuperHA.Render;

/// <summary>The energy cards' need: today's energy, from the energy dashboard settings.</summary>
public sealed record EnergyNeed : DataNeed
{
    public static readonly EnergyNeed Today = new();
}

/// <summary>A tracked device from the energy settings. <c>IncludedIn</c> is its parent device's statistic, if nested.</summary>
public sealed record EnergyDevice(string Statistic, string? Name, string? IncludedIn);

/// <summary>
/// The energy dashboard settings (<c>energy/get_prefs</c>), reduced to the statistics that matter
/// here. Reads both the older layout (grid <c>flow_from</c> / <c>flow_to</c> lists) and the newer one
/// (<c>stat_energy_from</c> / <c>stat_energy_to</c> directly on the grid source).
/// </summary>
public sealed record EnergyPrefs(IReadOnlyList<string> GridIn, IReadOnlyList<string> GridOut, IReadOnlyList<string> Solar,
    IReadOnlyList<string> BatteryOut, IReadOnlyList<string> BatteryIn, IReadOnlyList<EnergyDevice> Devices)
{
    public bool IsEmpty => GridIn.Count + Solar.Count + BatteryOut.Count == 0;

    public IEnumerable<string> AllStatistics =>
        GridIn.Concat(GridOut).Concat(Solar).Concat(BatteryOut).Concat(BatteryIn).Concat(Devices.Select(d => d.Statistic)).Distinct();

    public static EnergyPrefs Parse(JsonElement prefs)
    {
        List<string> gridIn = [], gridOut = [], solar = [], batteryOut = [], batteryIn = [];
        foreach (var source in prefs.Arr("energy_sources"))
        {
            switch (source.Str("type"))
            {
                case "grid":
                    gridIn.AddRange(source.Arr("flow_from").Select(f => f.Str("stat_energy_from")).OfType<string>());
                    gridOut.AddRange(source.Arr("flow_to").Select(f => f.Str("stat_energy_to")).OfType<string>());
                    if (source.Str("stat_energy_from") is { } from) gridIn.Add(from);
                    if (source.Str("stat_energy_to") is { } to) gridOut.Add(to);
                    break;
                case "solar":
                    if (source.Str("stat_energy_from") is { } produced) solar.Add(produced);
                    break;
                case "battery":
                    if (source.Str("stat_energy_from") is { } discharged) batteryOut.Add(discharged);
                    if (source.Str("stat_energy_to") is { } charged) batteryIn.Add(charged);
                    break;
            }
        }
        var devices = prefs.Arr("device_consumption")
            .Where(d => d.Str("stat_consumption") is not null)
            .Select(d => new EnergyDevice(d.Str("stat_consumption")!, d.Str("name"), d.Str("included_in_stat")))
            .ToList();
        return new EnergyPrefs(gridIn, gridOut, solar, batteryOut, batteryIn, devices);
    }
}

/// <summary>One hour's energy, in kWh.</summary>
public sealed record EnergyHour(DateTimeOffset Start, double FromGrid, double ToGrid, double Solar, double BatteryOut, double BatteryIn)
{
    /// <summary>Solar used in the home: what wasn't sent to the grid or into the battery.</summary>
    public double SolarUsed => Math.Max(0, Solar - ToGrid - BatteryIn);

    /// <summary>HA's total: from grid + solar − to grid + from battery − into battery.</summary>
    public double Consumption => Math.Max(0, FromGrid + Solar - ToGrid + BatteryOut - BatteryIn);
}

/// <summary>Today's energy so far: 24 hours (future ones empty) and each tracked device's total.</summary>
public sealed record EnergyDay(DateTime Date, IReadOnlyList<EnergyHour> Hours, IReadOnlyList<(EnergyDevice Device, double Kwh)> Devices,
    bool HasSolar, bool HasBattery, bool HasReturn)
{
    public double FromGrid => Hours.Sum(h => h.FromGrid);
    public double ToGrid => Hours.Sum(h => h.ToGrid);
    public double Solar => Hours.Sum(h => h.Solar);
    public double SolarUsed => Hours.Sum(h => h.SolarUsed);
    public double BatteryOut => Hours.Sum(h => h.BatteryOut);
    public double BatteryIn => Hours.Sum(h => h.BatteryIn);
    public double Consumption => Hours.Sum(h => h.Consumption);

    /// <summary>Devices not nested in another tracked device, biggest first.</summary>
    public IEnumerable<(EnergyDevice Device, double Kwh)> TopLevelDevices =>
        Devices.Where(d => d.Device.IncludedIn is null).OrderByDescending(d => d.Kwh);

    /// <summary>Consumption no tracked device accounts for.</summary>
    public double Untracked => Math.Max(0, Consumption - TopLevelDevices.Sum(d => d.Kwh));

    /// <summary>Builds the day from hourly (and, for the hour under way, 5-minute) statistic changes.</summary>
    public static EnergyDay Build(EnergyPrefs prefs, DateTime date, IReadOnlyDictionary<string, List<StatisticChange>> hourly,
        IReadOnlyDictionary<string, List<StatisticChange>> recent)
    {
        double[] Sum(IEnumerable<string> statistics)
        {
            var hours = new double[24];
            foreach (var stat in statistics)
            {
                // Hourly rows for finished hours; 5-minute rows fill in hours the hourly ones don't have yet.
                var covered = new HashSet<int>();
                foreach (var row in hourly.GetValueOrDefault(stat) ?? [])
                    if (row.Start.LocalDateTime.Date == date)
                    {
                        hours[row.Start.LocalDateTime.Hour] += row.Change;
                        covered.Add(row.Start.LocalDateTime.Hour);
                    }
                foreach (var row in recent.GetValueOrDefault(stat) ?? [])
                    if (row.Start.LocalDateTime.Date == date && !covered.Contains(row.Start.LocalDateTime.Hour))
                        hours[row.Start.LocalDateTime.Hour] += row.Change;
            }
            return hours;
        }

        var gridIn = Sum(prefs.GridIn);
        var gridOut = Sum(prefs.GridOut);
        var solar = Sum(prefs.Solar);
        var batteryOut = Sum(prefs.BatteryOut);
        var batteryIn = Sum(prefs.BatteryIn);
        var hours = Enumerable.Range(0, 24).Select(h => new EnergyHour(
            new DateTimeOffset(date.AddHours(h)), gridIn[h], gridOut[h], solar[h], batteryOut[h], batteryIn[h])).ToList();
        var devices = prefs.Devices.Select(d => (d, Sum([d.Statistic]).Sum())).ToList();
        return new EnergyDay(date, hours, devices, prefs.Solar.Count > 0, prefs.BatteryOut.Count > 0, prefs.GridOut.Count > 0);
    }
}
