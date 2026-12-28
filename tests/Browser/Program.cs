using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync();
var page = await browser.NewPageAsync(new()
{
    BaseURL = args[1],
    ViewportSize = new() { Width = int.Parse(args[2]), Height = int.Parse(args[3]) },
    IsMobile = bool.Parse(args[4]),
    HasTouch = bool.Parse(args[5])
});
Task Capture() => page.ScreenshotAsync(new() { Path = args[6], Animations = ScreenshotAnimations.Disabled });

await page.Context.Tracing.StartAsync(new() { Screenshots = true, Snapshots = true, Sources = true });
try
{
    switch (args[0])
    {
        case "beta-badge":
            await page.GotoAsync("/");
            var header = page.GetByRole(AriaRole.Banner);
            var title = header.GetByRole(AriaRole.Heading, new() { Name = "PetTrading Platform", Exact = true });
            var badge = header.GetByText("Beta", new() { Exact = true });
            await Expect(title).ToBeVisibleAsync();
            await Expect(badge).ToBeInViewportAsync(new() { Ratio = 1 });
            await Expect(badge).Not.ToHaveCSSAsync("background-color", "rgba(0, 0, 0, 0)");
            await Expect(badge).Not.ToHaveCSSAsync("border-top-left-radius", "0px");
            var heading = (await title.BoundingBoxAsync())!;
            var label = (await badge.BoundingBoxAsync())!;
            if (label.X <= heading.X + heading.Width ||
                Math.Abs(label.Y + label.Height / 2 - heading.Y - heading.Height / 2) >= 1)
                throw new InvalidOperationException("Badge must be centered to the right of the title");
            await Capture();
            break;
        case "missing-page":
            await page.GotoAsync("/missing-test-route");
            await Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("PetTrading Platform");
            var main = page.GetByRole(AriaRole.Main);
            await Expect(main).ToContainTextAsync("Page not found.");
            var back = main.GetByRole(AriaRole.Link, new() { Name = "Back to workspace" });
            await Expect(back).ToBeVisibleAsync();
            await Capture();
            await back.ClickAsync();
            await Expect(page).ToHaveURLAsync("/");
            await Expect(main).ToBeVisibleAsync();
            await Expect(main).Not.ToContainTextAsync("Page not found.");
            break;
        default:
            throw new ArgumentException("Unknown browser case");
    }
    await page.Context.Tracing.StopAsync();
}
catch
{
    await page.Context.Tracing.StopAsync(new() { Path = args[7] });
    if (!page.IsClosed) await page.ScreenshotAsync(new() { Path = args[8] });
    throw;
}
