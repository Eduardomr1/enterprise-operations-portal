import { expect, test, type Page } from '@playwright/test';

const DEMO_EMAIL = process.env.OPSCORE_DEMO_EMAIL ?? 'admin@opscore.local';
const DEMO_PASSWORD = process.env.OPSCORE_DEMO_PASSWORD ?? 'OpsAdmin2026!';

async function signInAsAdmin(page: Page): Promise<void> {
  await page.goto('/login');
  await expect(page.getByRole('heading', { name: 'Enterprise Operations Portal' })).toBeVisible();

  await page.locator('#email').fill(DEMO_EMAIL);
  await page.locator('#password').fill(DEMO_PASSWORD);
  await page.getByRole('button', { name: 'Sign In' }).click();

  await expect(
    page.getByRole('heading', { name: 'Executive Operations & Financial Dashboard' })
  ).toBeVisible();
}

test.describe('OpsCore Enterprise Operations Portal E2E', () => {
  test('authenticates via JWT login and renders Executive Dashboard KPIs', async ({ page }) => {
    await signInAsAdmin(page);

    await expect(page.getByText('Annual Portfolio Budget')).toBeVisible();
    await expect(page.getByText('Committed + Settled')).toBeVisible();
    await expect(page.getByText('SLA Compliance')).toBeVisible();
    await expect(page.getByText('Department Budget Envelopes (Spent vs. Reserved)')).toBeVisible();
    await expect(page.getByRole('img', { name: 'Monthly Commitments vs Expenses' })).toBeVisible();
  });

  test('navigates to Vendor Registry (/vendors) and inspects spend cap governance', async ({ page }) => {
    await signInAsAdmin(page);

    await page.goto('/vendors');
    await expect(
      page.getByRole('heading', { name: 'Vendor Registry & Contract Spend Cap Governance' })
    ).toBeVisible();

    await expect(page.getByText('Registered Vendors')).toBeVisible();
    await expect(page.getByText('Visible Contract Caps')).toBeVisible();
    await expect(page.getByText('Remaining Headroom')).toBeVisible();
    await expect(page.getByRole('button', { name: '+ Register Vendor' })).toBeVisible();
    await expect(page.locator('table.data-table tbody tr').first()).toBeVisible();
  });

  test('navigates to Budget Forecast (/forecast) and recalculates burn-rate scorecard', async ({ page }) => {
    await signInAsAdmin(page);

    await page.goto('/forecast');
    await expect(
      page.getByRole('heading', { name: 'Executive Budget Forecast & Burn-Rate Analytics' })
    ).toBeVisible();

    await expect(page.getByText('Annual Budget Envelope')).toBeVisible();
    await expect(page.getByText('Projected Year-End Spend')).toBeVisible();
    await expect(page.getByText('Departmental Burn-Rate & EOY Projection Scorecard')).toBeVisible();

    const elapsedSelect = page.locator('select.select').first();
    await elapsedSelect.selectOption('3');
    await page.getByRole('button', { name: 'Recalculate' }).click();

    await expect(page.locator('table.data-table tbody tr').first()).toBeVisible();
  });

  test('runs the Multi-Level Approval Simulator (/approvals) for high-value routing', async ({ page }) => {
    await signInAsAdmin(page);

    await page.goto('/approvals');
    await expect(
      page.getByRole('heading', { name: 'Multi-Level Approval Policies & Threshold Governance' })
    ).toBeVisible();

    await expect(page.getByText('Interactive Approval Simulator')).toBeVisible();

    const amountInput = page.locator('input[type="number"]').first();
    await amountInput.fill('75000');
    await page.getByRole('button', { name: 'Simulate Routing' }).click();

    await expect(page.getByText('Routing Outcome')).toBeVisible();
    await expect(page.getByText('Required Approver Role')).toBeVisible();
  });
});
