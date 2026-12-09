using FqOfficeReservation.Domain;

namespace FqOfficeReservation.Application;

/// <summary>Creates a starting layout on an empty database so the app is usable right away.</summary>
public static class Seeder
{
    public static async Task SeedAsync(IAppStore store, CancellationToken ct = default)
    {
        if ((await store.GetFloorsAsync(ct)).Count > 0) return;

        var floor = new Floor { Name = "Büro", SortOrder = 0 };
        await store.SaveFloorAsync(floor, ct);

        // Two rows of desk islands as a placeholder layout; replace via Admin → Grundriss.
        var desks = new List<Desk>();
        var n = 1;
        foreach (var row in new[] { 18.0, 58.0 })
        {
            foreach (var col in new[] { 10.0, 34.0, 58.0 })
            {
                foreach (var (dx, dy) in new[] { (0.0, 0.0), (10.0, 0.0), (0.0, 14.0), (10.0, 14.0) })
                {
                    desks.Add(new Desk
                    {
                        FloorId = floor.Id,
                        Name = $"P{n++:00}",
                        X = col + dx, Y = row + dy, Width = 9.5, Height = 13,
                    });
                }
            }
        }
        await store.SaveDesksAsync(desks, [], ct);
    }
}
