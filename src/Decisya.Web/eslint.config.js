import jsxA11y from 'eslint-plugin-jsx-a11y';
import reactHooks from 'eslint-plugin-react-hooks';
import tseslint from 'typescript-eslint';

// Flat config: typescript-eslint (recommended, type-checked), jsx-a11y (strict), react-hooks.
// The two react-hooks rules are registered by hand so the config does not depend on the
// preset names, which differ between plugin majors.
export default tseslint.config(
  { ignores: ['node_modules', 'test-results', 'playwright-report', 'dist'] },
  ...tseslint.configs.recommendedTypeChecked,
  {
    files: ['**/*.{ts,tsx}'],
    languageOptions: {
      parserOptions: {
        projectService: true,
        tsconfigRootDir: import.meta.dirname,
      },
    },
  },
  {
    files: ['**/*.tsx'],
    ...jsxA11y.flatConfigs.strict,
  },
  {
    files: ['**/*.tsx'],
    plugins: { 'react-hooks': reactHooks },
    rules: {
      'react-hooks/rules-of-hooks': 'error',
      'react-hooks/exhaustive-deps': 'error',
    },
  },
  {
    files: ['**/*.js'],
    ...tseslint.configs.disableTypeChecked,
  },
  // R-W1 (#342, NFR-89): no floating point on amounts. Amounts are bigint minor units; text is
  // parsed and formatted digit by digit in src/money/minor-units.ts. The one conversion to a
  // number carries its own disable comment. calendar-date.ts handles no amount: it is the one
  // named exception, because the leap-year rule needs the remainder operator.
  {
    files: ['src/money/**/*.ts', 'src/api/ledger.ts', 'src/accounts/**/*.{ts,tsx}'],
    ignores: ['**/*.test.ts', 'src/accounts/calendar-date.ts'],
    rules: {
      'no-restricted-globals': [
        'error',
        { name: 'parseFloat', message: 'No floating point on amounts (R-W1).' },
        { name: 'parseInt', message: 'No floating point on amounts (R-W1).' },
        { name: 'Math', message: 'No floating point on amounts (R-W1).' },
        // R-W17 (#393): the server decides today. No browser clock in the screen, the client or the money code.
        { name: 'Date', message: 'No browser clock: the server decides today (R-W17).' },
        { name: 'Temporal', message: 'No browser clock: the server decides today (R-W17).' },
      ],
      'no-restricted-properties': [
        'error',
        { object: 'Number', property: 'parseFloat', message: 'No floating point on amounts (R-W1).' },
        { object: 'Number', property: 'parseInt', message: 'No floating point on amounts (R-W1).' },
        { object: 'Math', message: 'No floating point on amounts (R-W1).' },
        { object: 'Intl', property: 'NumberFormat', message: 'Amounts are formatted by formatMoney.' },
        { property: 'toFixed', message: 'No floating point on amounts (R-W1).' },
        { property: 'toPrecision', message: 'No floating point on amounts (R-W1).' },
        { property: 'toLocaleString', message: 'Amounts are formatted by formatMoney.' },
      ],
      'no-restricted-syntax': [
        'error',
        { selector: "CallExpression[callee.name='Number']", message: 'No Number() on amounts (R-W1).' },
        { selector: "NewExpression[callee.name='Number']", message: 'No Number() on amounts (R-W1).' },
        { selector: "UnaryExpression[operator='+']", message: 'No unary plus on amounts (R-W1).' },
        { selector: "BinaryExpression[operator='*']", message: 'No arithmetic on amounts (R-W1).' },
        { selector: "BinaryExpression[operator='/']", message: 'No arithmetic on amounts (R-W1).' },
        { selector: "BinaryExpression[operator='%']", message: 'No arithmetic on amounts (R-W1).' },
        { selector: "BinaryExpression[operator='**']", message: 'No arithmetic on amounts (R-W1).' },
        { selector: "AssignmentExpression[operator='*=']", message: 'No arithmetic on amounts (R-W1).' },
        { selector: "AssignmentExpression[operator='/=']", message: 'No arithmetic on amounts (R-W1).' },
        { selector: "AssignmentExpression[operator='%=']", message: 'No arithmetic on amounts (R-W1).' },
        { selector: "AssignmentExpression[operator='**=']", message: 'No arithmetic on amounts (R-W1).' },
      ],
    },
  },
);
