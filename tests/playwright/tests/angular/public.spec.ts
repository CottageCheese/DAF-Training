import { test, expect } from '@playwright/test';
import { checkPageA11y } from '../../helpers/axe';

test.describe('Angular public pages', () => {
  test('login', async ({ page }, testInfo) => {
    await page.goto('/login');
    await page.waitForLoadState('networkidle');
    await checkPageA11y(page, testInfo);
  });

  test('health badge is announced to assistive tech', async ({ page }) => {
    await page.goto('/login');
    await page.waitForLoadState('networkidle');

    const badge = page.locator('.health-badge');
    await expect(badge).toBeVisible();
    await expect(badge).toHaveAttribute('role', 'status');
    await expect(badge).toHaveAttribute('aria-live', 'polite');
    await expect(badge).toHaveAttribute('aria-label', /API health: /);
  });

  test('register', async ({ page }, testInfo) => {
    await page.goto('/register');
    await page.waitForLoadState('networkidle');
    await checkPageA11y(page, testInfo);
  });

  test('leaderboard', async ({ page }, testInfo) => {
    await page.goto('/leaderboard');
    await page.waitForLoadState('networkidle');
    await checkPageA11y(page, testInfo);
  });
});
