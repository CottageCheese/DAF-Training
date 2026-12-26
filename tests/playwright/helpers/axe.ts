import { Page, TestInfo, expect } from '@playwright/test';
import { AxeBuilder } from '@axe-core/playwright';

export async function checkPageA11y(page: Page, testInfo: TestInfo): Promise<void> {
  // Finish any running CSS animations before axe scans the DOM. Without
  // this, entry animations (e.g. .result-row's fade-in) leave elements at
  // partial opacity when axe reads computed styles, dropping foreground
  // colors below the 4.5:1 WCAG AA contrast ratio and producing flaky
  // color-contrast failures. a.finish() on infinite animations throws, so
  // swallow per-animation errors rather than aborting the loop.
  await page.evaluate(() => {
    for (const a of document.getAnimations()) {
      try {
        a.finish();
      } catch {
        /* infinite animation — skip */
      }
    }
  });

  const results = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa', 'best-practice'])
    .analyze();

  await testInfo.attach('axe-violations', {
    body: JSON.stringify(results.violations, null, 2),
    contentType: 'application/json',
  });

  if (results.violations.length > 0) {
    const summary = results.violations
      .map((v) => `[${v.impact}] ${v.id}: ${v.description}\n  Nodes: ${v.nodes.length}`)
      .join('\n');
    expect.soft(results.violations, `Axe violations on ${page.url()}:\n${summary}`).toHaveLength(0);
  }
}
