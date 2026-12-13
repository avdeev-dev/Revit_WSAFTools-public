using System;
using VKiPT.Utilities.GwsLength;

internal static class GwsRoutePlannerTests
{
    static RoutePoint P(double x, double y) => new RoutePoint(x, y);
    static RouteRect R(double x0, double y0, double x1, double y1) => new RouteRect(x0, y0, x1, y1);

    internal static void Run(Action<bool, string> check)
    {
        var clear = GwsRoutePlanner.Find(P(0, 0), P(1000, 1000), new RouteRect[0], 0, 100, 2500);
        check(clear.Success && Math.Abs(clear.LengthMm - 2000) < 1e-6, "GWS direct orthogonal route");
        check(clear.Points.Count >= 2 && clear.Points[0].X == 0 && clear.Points[0].Y == 0 &&
              clear.Points[clear.Points.Count - 1].X == 1000 && clear.Points[clear.Points.Count - 1].Y == 1000,
              "GWS exact endpoints");
        for (int i = 1; i < clear.Points.Count; i++)
            check(Math.Abs(clear.Points[i - 1].X - clear.Points[i].X) < 1e-6 ||
                  Math.Abs(clear.Points[i - 1].Y - clear.Points[i].Y) < 1e-6, "GWS orthogonal segments");

        var around = GwsRoutePlanner.Find(P(0, 0), P(1000, 0),
            new[] { R(400, -100, 600, 100) }, 0, 100, 2000);
        check(around.Success && around.LengthMm > 1000 && around.LengthMm <= 2000, "GWS obstacle detour");
        bool crosses = false;
        for (int i = 1; i < around.Points.Count; i++)
        {
            RoutePoint a = around.Points[i - 1], b = around.Points[i];
            if (Math.Abs(a.Y - b.Y) < 1e-6 && a.Y >= -100 && a.Y <= 100 &&
                Math.Max(Math.Min(a.X, b.X), 400) <= Math.Min(Math.Max(a.X, b.X), 600) + 1e-6) crosses = true;
            if (Math.Abs(a.X - b.X) < 1e-6 && a.X >= 400 && a.X <= 600 &&
                Math.Max(Math.Min(a.Y, b.Y), -100) <= Math.Min(Math.Max(a.Y, b.Y), 100) + 1e-6) crosses = true;
        }
        check(!crosses, "GWS detour does not cross obstacle");

        var tooShort = GwsRoutePlanner.Find(P(0, 0), P(1000, 0),
            new[] { R(400, -100, 600, 100) }, 0, 100, 1200);
        check(!tooShort.Success, "GWS detour respects max length");

        var blocked = GwsRoutePlanner.Find(P(0, 0), P(1000, 0),
            new[] { R(400, -5000, 600, 5000) }, 0, 100, 2000);
        check(!blocked.Success, "GWS solid wall blocks route");

        var clearance = GwsRoutePlanner.Find(P(0, 0), P(1000, 0),
            new[] { R(400, -100, 600, 100) }, 150, 100, 2000);
        check(clearance.Success && clearance.LengthMm > around.LengthMm, "GWS configurable obstacle clearance");

        var same = GwsRoutePlanner.Find(P(0, 0), P(0, 0), new RouteRect[0], 0, 100, 100);
        check(same.Success && same.LengthMm == 0 && same.Points.Count == 1, "GWS coincident endpoints");

        var invalid = GwsRoutePlanner.Find(P(double.NaN, 0), P(1, 1), new RouteRect[0], 0, 100, 1000);
        check(!invalid.Success, "GWS rejects non-finite coordinates");

        var limited = GwsRoutePlanner.Find(P(0, 0), P(1000, 0), new RouteRect[0], 0, 25, 1000, 100);
        check(!limited.Success, "GWS bounds search memory");
    }
}