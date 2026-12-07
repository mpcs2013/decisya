import { describe, expect, it } from 'vitest';
import { TOO_MANY_REQUESTS_MESSAGE } from '../api/bff';
import {
  correctFailureView,
  createFailureView,
  deleteFailureView,
  listFailureView,
  renameFailureView,
} from './alert-view';
import {
  CORRECT_FAILED,
  CORRECT_HAS_TRANSACTIONS,
  CORRECT_INVALID,
  CORRECT_UNCHANGED,
  CREATE_FAILED,
  CREATE_INVALID,
  DELETED_AFTER_NAME,
  DELETED_BEFORE_NAME,
  DELETE_FAILED,
  DELETE_HAS_TRANSACTIONS,
  LIST_FAILED,
  LIST_FORBIDDEN,
  MEMBER_STATEMENT,
  OPENING_DATE_TOO_FAR_UNNAMED,
  RENAME_FAILED,
  RENAME_INVALID,
  RENAME_NOT_FOUND,
  SESSION_ENDED,
  WRITE_FORBIDDEN,
  decimalsText,
  deletedText,
  futureDateWarning,
  limitRefusedText,
  openingDateTooFarText,
  usageText,
} from './messages';

// R-W9: every status of the G2 D5 table ends in one fixed text; a server value never reaches it.

describe('the fixed messages of D5', () => {
  it('maps the list failures', () => {
    expect(listFailureView({ kind: 'failed' })).toEqual({ text: LIST_FAILED, signIn: false });
    expect(listFailureView({ kind: 'session-ended' })).toEqual({ text: SESSION_ENDED, signIn: true });
    expect(listFailureView({ kind: 'forbidden' })).toEqual({ text: LIST_FORBIDDEN, signIn: false });
    expect(listFailureView({ kind: 'rate-limited' })).toEqual({ text: TOO_MANY_REQUESTS_MESSAGE, signIn: false });
  });

  it('maps the create outcomes', () => {
    expect(createFailureView({ kind: 'invalid' }).text).toBe(CREATE_INVALID);
    expect(createFailureView({ kind: 'forbidden' }).text).toBe(WRITE_FORBIDDEN);
    expect(createFailureView({ kind: 'failed' }).text).toBe(CREATE_FAILED);
    expect(createFailureView({ kind: 'session-ended' })).toEqual({ text: SESSION_ENDED, signIn: true });
    expect(createFailureView({ kind: 'rate-limited' }).text).toBe(TOO_MANY_REQUESTS_MESSAGE);
  });

  it('names the limit of the server in a limit refusal', () => {
    expect(createFailureView({ kind: 'limit-reached', limit: 2 }).text).toBe(
      'You can have at most 2 accounts on your plan, so this account was not created.',
    );
    expect(createFailureView({ kind: 'limit-reached', limit: 5 }).text).toContain('at most 5 accounts');
    expect(createFailureView({ kind: 'limit-reached', limit: null }).text).toBe(
      'You have reached the account limit of your plan, so this account was not created.',
    );
  });

  it('maps the rename outcomes', () => {
    expect(renameFailureView({ kind: 'invalid' }).text).toBe(RENAME_INVALID);
    expect(renameFailureView({ kind: 'not-found' }).text).toBe(RENAME_NOT_FOUND);
    expect(renameFailureView({ kind: 'forbidden' }).text).toBe(WRITE_FORBIDDEN);
    expect(renameFailureView({ kind: 'failed' }).text).toBe(RENAME_FAILED);
    expect(renameFailureView({ kind: 'session-ended' }).signIn).toBe(true);
  });

  it('maps the date refusal with the server number, never a number of the page', () => {
    expect(createFailureView({ kind: 'date-too-far', maxDaysAhead: 45 }).text).toBe(
      'The opening date can be at most 45 days in the future.',
    );
    expect(createFailureView({ kind: 'date-too-far', maxDaysAhead: null }).text).toBe(OPENING_DATE_TOO_FAR_UNNAMED);
    expect(openingDateTooFarText(180)).toContain('180');
    expect(openingDateTooFarText(null)).toBe('The opening date is too far in the future.');
  });

  it('writes the warning in the singular and the plural', () => {
    expect(futureDateWarning(1)).toBe('The opening date is 1 day in the future.');
    expect(futureDateWarning(12)).toBe('The opening date is 12 days in the future.');
    expect(futureDateWarning(30)).toBe('The opening date is 30 days in the future.');
  });

  it('writes the deletion text with the name', () => {
    expect(deletedText('Travel')).toBe('The account Travel was deleted.');
    expect(`${DELETED_BEFORE_NAME}Travel${DELETED_AFTER_NAME}`).toBe(deletedText('Travel'));
  });

  it('maps the correction outcomes (D5 of #393)', () => {
    expect(correctFailureView({ kind: 'invalid' }).text).toBe(CORRECT_INVALID);
    expect(correctFailureView({ kind: 'unchanged' }).text).toBe(CORRECT_UNCHANGED);
    expect(correctFailureView({ kind: 'has-transactions' }).text).toBe(CORRECT_HAS_TRANSACTIONS);
    expect(correctFailureView({ kind: 'not-found' }).text).toBe(RENAME_NOT_FOUND);
    expect(correctFailureView({ kind: 'date-too-far', maxDaysAhead: 45 }).text).toContain('45');
    expect(correctFailureView({ kind: 'forbidden' }).text).toBe(WRITE_FORBIDDEN);
    expect(correctFailureView({ kind: 'failed' }).text).toBe(CORRECT_FAILED);
    expect(correctFailureView({ kind: 'session-ended' })).toEqual({ text: SESSION_ENDED, signIn: true });
    expect(correctFailureView({ kind: 'rate-limited' }).text).toBe(TOO_MANY_REQUESTS_MESSAGE);
  });

  it('maps the deletion outcomes (D5 of #393)', () => {
    expect(deleteFailureView({ kind: 'has-transactions' }).text).toBe(DELETE_HAS_TRANSACTIONS);
    expect(deleteFailureView({ kind: 'not-found' }).text).toBe(RENAME_NOT_FOUND);
    expect(deleteFailureView({ kind: 'forbidden' }).text).toBe(WRITE_FORBIDDEN);
    expect(deleteFailureView({ kind: 'failed' }).text).toBe(DELETE_FAILED);
    expect(deleteFailureView({ kind: 'session-ended' })).toEqual({ text: SESSION_ENDED, signIn: true });
    expect(deleteFailureView({ kind: 'rate-limited' }).text).toBe(TOO_MANY_REQUESTS_MESSAGE);
  });

  it('says add, change or delete in the owner-only texts', () => {
    expect(MEMBER_STATEMENT).toBe('Only the owner of this space can add, change or delete accounts.');
    expect(WRITE_FORBIDDEN).toBe(
      'Only the owner of this space can add, change or delete accounts. If you are the owner, reload the page and try again.',
    );
  });

  it('writes the limit use as text', () => {
    expect(usageText(2, 2)).toBe('2 of 2 accounts used');
    expect(usageText(0, 2)).toBe('0 of 2 accounts used');
    expect(usageText(1, 2)).toBe('1 of 2 accounts used');
    expect(usageText(1, null)).toBe('1 account used');
    expect(usageText(2, null)).toBe('2 accounts used');
    expect(usageText(0, null)).toBe('0 accounts used');
    expect(usageText(2, null)).not.toContain(' of ');
  });

  it('writes the decimal-places text', () => {
    expect(decimalsText('EUR', 2)).toBe('EUR allows at most 2 decimal places.');
    expect(limitRefusedText(3)).toContain('3');
  });
});
