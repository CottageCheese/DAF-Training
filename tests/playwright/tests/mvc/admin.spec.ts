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

  test('admin action log', async ({ page }, testInfo) => {
    await page.goto('/Admin/AdminActionLog');
    await page.waitForLoadState('networkidle');
    await checkPageA11y(page, testInfo);
  });

  test('admin action log pager prev/next are keyboard-reachable', async ({ page }) => {
    await page.goto('/Admin/AdminActionLog');
    await page.waitForLoadState('networkidle');

    const pager = page.getByRole('navigation', { name: 'Admin action log pagination' });
    const hasPager = await pager.count();
    test.skip(hasPager === 0, 'Pager only renders when there are audit entries');

    const newer = pager.getByRole('link', { name: /Newer/ });
    const older = pager.getByRole('link', { name: /Older/ });

    // At least one direction should be a real link on any given page. Both can be
    // disabled only when total <= pageSize (single page) — guard the test accordingly.
    const activeNewer = await newer.count();
    const activeOlder = await older.count();
    test.skip(activeNewer + activeOlder === 0, 'Single-page result set, nothing to tab to');

    const target = activeOlder > 0 ? older : newer;
    await target.focus();
    await expect(target).toBeFocused();
  });

  test('training audit log pager prev/next are keyboard-reachable', async ({ page }) => {
    await page.goto('/Admin/AuditLog');
    await page.waitForLoadState('networkidle');

    const pager = page.getByRole('navigation', { name: 'Training audit log pagination' });
    const hasPager = await pager.count();
    test.skip(hasPager === 0, 'Pager only renders when there are audit entries');

    const newer = pager.getByRole('link', { name: /Newer/ });
    const older = pager.getByRole('link', { name: /Older/ });

    const activeNewer = await newer.count();
    const activeOlder = await older.count();
    test.skip(activeNewer + activeOlder === 0, 'Single-page result set, nothing to tab to');

    const target = activeOlder > 0 ? older : newer;
    await target.focus();
    await expect(target).toBeFocused();
  });

  test('messaging health', async ({ page }, testInfo) => {
    await page.goto('/Messaging/Health');
    await page.waitForLoadState('networkidle');
    await checkPageA11y(page, testInfo);
  });

  test('poisoned-row action buttons are keyboard-reachable with accessible names', async ({
    page,
  }) => {
    await page.goto('/Messaging/Health');
    await page.waitForLoadState('networkidle');

    const poisonedTable = page.getByRole('table', { name: 'Poisoned outbox rows' });
    const hasPoisoned = await poisonedTable.count();
    test.skip(hasPoisoned === 0, 'No poisoned rows present in test environment');

    const reset = poisonedTable.getByRole('button', { name: /Reset & retry/i }).first();
    const discard = poisonedTable.getByRole('button', { name: /^Discard$/ }).first();

    await expect(reset).toBeVisible();
    await expect(discard).toBeVisible();

    // Tab through from the table header so both buttons are reachable in document order.
    await reset.focus();
    await expect(reset).toBeFocused();
    await page.keyboard.press('Tab');
    await expect(discard).toBeFocused();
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
