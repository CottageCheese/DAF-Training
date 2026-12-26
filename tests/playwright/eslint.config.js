// @ts-check
const eslint = require('@eslint/js');
const tseslint = require('typescript-eslint');
const playwright = require('eslint-plugin-playwright');

module.exports = tseslint.config(
  {
    ignores: ['node_modules/**', 'test-results/**', 'playwright-report/**', 'dist/**'],
  },
  {
    files: ['**/*.ts'],
    extends: [eslint.configs.recommended, ...tseslint.configs.recommended],
    rules: {
      '@typescript-eslint/no-unused-vars': [
        'warn',
        { argsIgnorePattern: '^_', varsIgnorePattern: '^_' },
      ],
      '@typescript-eslint/no-explicit-any': 'warn',
    },
  },
  {
    // Playwright-specific rules only for test specs, not config/helpers.
    files: ['tests/**/*.spec.ts', 'tests/**/*.setup.ts'],
    ...playwright.configs['flat/recommended'],
    rules: {
      ...playwright.configs['flat/recommended'].rules,
      // Axe needs the page fully settled; waitForLoadState('networkidle')
      // is the right call here even if it's the wrong default for app tests.
      'playwright/no-networkidle': 'warn',
      // Assertions live inside the shared expectNoViolations helper, so
      // the top-level test bodies read as assertion-less.
      'playwright/expect-expect': 'off',
      'playwright/no-conditional-expect': 'warn',
    },
  },
);
