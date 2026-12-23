import { test, expect } from '@playwright/test';
import * as fs from 'fs';
import { checkPageA11y } from '../../helpers/axe';
import { MVC_ADMIN_STATE_PATH, TEST_DATA_PATH } from '../../config';

test.use({ storageState: MVC_ADMIN_STATE_PATH });

test.describe('MVC admin pages', () => {
  let trainingId: number;
  let questionId: number;

  test.beforeAll(async () => {
    const data = JSON.parse(fs.readFileSync(TEST_DATA_PATH, 'utf-8'));
    trainingId = data.trainingId;
    questionId = data.questionId;
  });

  test('admin training list', async ({ page }, testInfo) => {
    await page.goto('/Admin/Index');
    await page.waitForLoadState('networkidle');
    await checkPageA11y(page, testInfo);
  });

  test('create training', async ({ page }, testInfo) => {
    await page.goto('/Admin/Create');
    await page.waitForLoadState('networkidle');
    await checkPageA11y(page, testInfo);
  });

  test('training details', async ({ page }, testInfo) => {
    await page.goto(`/Admin/Details/${trainingId}`);
    await page.waitForLoadState('networkidle');
    await checkPageA11y(page, testInfo);
  });

  test('edit training', async ({ page }, testInfo) => {
    await page.goto(`/Admin/Edit/${trainingId}`);
    await page.waitForLoadState('networkidle');
    await checkPageA11y(page, testInfo);
  });

  test('add question', async ({ page }, testInfo) => {
    await page.goto(`/Admin/AddQuestion?trainingId=${trainingId}`);
    await page.waitForLoadState('networkidle');
    await checkPageA11y(page, testInfo);
  });

  test('edit question', async ({ page }, testInfo) => {
    test.skip(!questionId, 'No question ID available in test data');
    await page.goto(`/Admin/EditQuestion?trainingId=${trainingId}&questionId=${questionId}`);
    await page.waitForLoadState('networkidle');
    await checkPageA11y(page, testInfo);
  });

  test('training results', async ({ page }, testInfo) => {
    await page.goto(`/Admin/TrainingResults/${trainingId}`);
    await page.waitForLoadState('networkidle');
    await checkPageA11y(page, testInfo);
  });

  test('audit log', async ({ page }, testInfo) => {
    await page.goto('/Admin/AuditLog');
    await page.waitForLoadState('networkidle');
    await checkPageA11y(page, testInfo);
  });

  test('messaging health', async ({ page }, testInfo) => {
    await page.goto('/Messaging/Health');
    await page.waitForLoadState('networkidle');
    await checkPageA11y(page, testInfo);
  });

  test('messaging dlq', async ({ page }, testInfo) => {
    await page.goto('/Messaging/Dlq?subscription=training-result-notification');
    await page.waitForLoadState('networkidle');
    await checkPageA11y(page, testInfo);
  });

  test('messaging dlq without subscription redirects to health', async ({ page }) => {
    await page.goto('/Messaging/Dlq');
    await page.waitForLoadState('networkidle');
    await expect(page).toHaveURL(/\/Messaging\/Health$/);
    await expect(page.getByRole('heading', { name: 'Messaging health' })).toBeVisible();
  });

  test('messaging dlq shows empty-state status when queue is empty', async ({ page }) => {
    await page.goto('/Messaging/Dlq?subscription=training-result-notification');
    await page.waitForLoadState('networkidle');
    const empty = page.getByRole('status').filter({ hasText: 'No dead-lettered messages' });
    const table = page.getByRole('table', { name: 'Dead-letter messages' });
    const hasEmpty = await empty.count();
    if (hasEmpty > 0) {
      await expect(empty).toBeVisible();
      await expect(page.getByRole('button', { name: 'Replay all' })).toHaveCount(0);
    } else {
      await expect(table).toBeVisible();
    }
  });

  test('messaging health pause/resume toggle', async ({ page }) => {
    await page.goto('/Messaging/Health');
    const toggle = page.locator('#refresh-toggle');
    await expect(toggle).toHaveAttribute('aria-pressed', 'true');
    // Fire the handler via element.click() in-page to avoid any Playwright
    // actionability interception — the IIFE attaches the listener synchronously
    // at the bottom of the body, so by the time the locator resolves it is wired.
    await toggle.evaluate((el: HTMLButtonElement) => el.click());
    await expect(toggle).toHaveAttribute('aria-pressed', 'false');
    await toggle.evaluate((el: HTMLButtonElement) => el.click());
    await expect(toggle).toHaveAttribute('aria-pressed', 'true');
  });

  test('access denied', async ({ page }, testInfo) => {
    await page.goto('/Account/AccessDenied');
    await page.waitForLoadState('networkidle');
    await checkPageA11y(page, testInfo);
  });

  test('error page', async ({ page }, testInfo) => {
    await page.goto('/Home/Error');
    await page.waitForLoadState('networkidle');
    await checkPageA11y(page, testInfo);
  });
});

test.describe('MVC admin anonymous pages', () => {
  test.use({ storageState: { cookies: [], origins: [] } });

  test('login', async ({ page }, testInfo) => {
    await page.goto('/Account/Login');
    await page.waitForLoadState('networkidle');
    await checkPageA11y(page, testInfo);
  });
});
