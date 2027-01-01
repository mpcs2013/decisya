import jsxA11y from 'eslint-plugin-jsx-a11y';
import reactHooks from 'eslint-plugin-react-hooks';
import tseslint from 'typescript-eslint';

// The restricted constructs of R-W1, R-W17 and R-W23, as lists so a named exception can drop one
// entry and keep the rest (a rule given twice would replace the whole list).
const FLOAT = 'No floating point on amounts (R-W1).';
const ARITHMETIC = 'No arithmetic on amounts (R-W1).';
const CLOCK = 'No browser clock: the server decides today (R-W17).';
const floatGlobals = [
  { name: 'parseFloat', message: FLOAT },
  { name: 'parseInt', message: FLOAT },
  { name: 'Math', message: FLOAT },
];
// R-W17 (#393): no browser clock in the screens, the client or the money code. `performance` joins
// the list in #417 (R-W23): the page clock reads it, and nothing else may.
const clockGlobals = [
  { name: 'Date', message: CLOCK },
  { name: 'Temporal', message: CLOCK },
];
const performanceGlobals = [{ name: 'performance', message: CLOCK }];
const mathProperties = [{ object: 'Math', message: FLOAT }];
const floatProperties = [
  { object: 'Number', property: 'parseFloat', message: FLOAT },
  { object: 'Number', property: 'parseInt', message: FLOAT },
  { object: 'Intl', property: 'NumberFormat', message: 'Amounts are formatted by formatMoney.' },
  { property: 'toFixed', message: FLOAT },
  { property: 'toPrecision', message: FLOAT },
  { property: 'toLocaleString', message: 'Amounts are formatted by formatMoney.' },
];
const numberSyntax = [
  { selector: "CallExpression[callee.name='Number']", message: 'No Number() on amounts (R-W1).' },
  { selector: "NewExpression[callee.name='Number']", message: 'No Number() on amounts (R-W1).' },
  { selector: "UnaryExpression[operator='+']", message: 'No unary plus on amounts (R-W1).' },
];
const arithmeticSyntax = [
  { selector: "BinaryExpression[operator='*']", message: ARITHMETIC },
  { selector: "BinaryExpression[operator='/']", message: ARITHMETIC },
  { selector: "BinaryExpression[operator='%']", message: ARITHMETIC },
  { selector: "BinaryExpression[operator='**']", message: ARITHMETIC },
  { selector: "AssignmentExpression[operator='*=']", message: ARITHMETIC },
  { selector: "AssignmentExpression[operator='/=']", message: ARITHMETIC },
  { selector: "AssignmentExpression[operator='%=']", message: ARITHMETIC },
  { selector: "AssignmentExpression[operator='**=']", message: ARITHMETIC },
];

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
  // R-W1 (#342, NFR-89) and R-W23 (#417): no floating point on amounts, and no browser clock in the
  // screens, the client or the money code. Amounts are bigint minor units; text is parsed and
  // formatted digit by digit in src/money/minor-units.ts. The one conversion to a number carries its
  // own disable comment. Three files are the named exceptions, because none of them handles an amount:
  // calendar-date.ts (the leap-year rule needs the remainder operator), undo-time.ts (the countdown
  // needs division, the remainder and Math; no Date) and page-clock.ts (the one browser clock of the
  // page: Date and performance, nothing else).
  {
    files: [
      'src/money/**/*.ts',
      'src/api/ledger.ts',
      'src/accounts/**/*.{ts,tsx}',
      'src/categories/**/*.{ts,tsx}',
      'src/transactions/**/*.{ts,tsx}',
      'src/transaction-list/**/*.{ts,tsx}',
      'src/shared/**/*.{ts,tsx}',
    ],
    ignores: [
      '**/*.test.ts',
      'src/shared/calendar-date.ts',
      'src/transactions/undo-time.ts',
      'src/transactions/page-clock.ts',
    ],
    rules: {
      'no-restricted-globals': ['error', ...floatGlobals, ...clockGlobals, ...performanceGlobals],
      'no-restricted-properties': ['error', ...mathProperties, ...floatProperties],
      'no-restricted-syntax': ['error', ...numberSyntax, ...arithmeticSyntax],
    },
  },
  // undo-time.ts: exempt from the arithmetic, Math and Number entries only. No clock.
  {
    files: ['src/transactions/undo-time.ts'],
    rules: {
      'no-restricted-globals': [
        'error',
        ...floatGlobals.filter((entry) => entry.name !== 'Math'),
        ...clockGlobals,
        ...performanceGlobals,
      ],
      'no-restricted-properties': ['error', ...floatProperties],
    },
  },
  // page-clock.ts: exempt from the Date and performance entries only. No arithmetic beyond + and -.
  {
    files: ['src/transactions/page-clock.ts'],
    rules: {
      'no-restricted-globals': [
        'error',
        ...floatGlobals,
        ...clockGlobals.filter((entry) => entry.name !== 'Date'),
      ],
      'no-restricted-properties': ['error', ...mathProperties, ...floatProperties],
      'no-restricted-syntax': ['error', ...numberSyntax, ...arithmeticSyntax],
    },
  },
);
