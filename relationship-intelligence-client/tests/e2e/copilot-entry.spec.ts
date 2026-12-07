import { expect, test } from "@playwright/test";
import { expectSignedIn, loginViaApi } from "./helpers";

test.describe("co-pilot entry points and error text", () => {
  test.beforeEach(async ({ page }) => {
    await loginViaApi(page);
    await expectSignedIn(page);
  });

  test("the co-pilot is reachable from the mobile bar", async ({ page }) => {
    await page.setViewportSize({ width: 390, height: 844 });
    // The sidebar is hidden at this width; the mobile bar must carry the
    // launcher (it is the last matching button in DOM order).
    await page.getByRole("button", { name: "Ask co-pilot" }).last().click();
    await expect(
      page.getByRole("dialog", { name: "Relationship co-pilot" }),
    ).toBeVisible();
  });

  test("a ProblemDetails conflict shows the actionable detail, not the reason phrase", async ({
    page,
  }) => {
    await page.route("**/api/Copilot/PostBriefing", (route) =>
      route.fulfill({
        status: 409,
        contentType: "application/problem+json",
        body: JSON.stringify({
          title: "Conflict",
          status: 409,
          detail:
            "No AI provider is configured. Open the co-pilot settings and choose a provider, model, and API key first.",
        }),
      }),
    );
    await page.evaluate(() => localStorage.removeItem("ri.briefing"));
    await page.reload();

    await expect(page.getByText(/No AI provider is configured/i)).toBeVisible();
    await expect(page.getByText("Conflict.", { exact: true })).toHaveCount(0);
  });
});
