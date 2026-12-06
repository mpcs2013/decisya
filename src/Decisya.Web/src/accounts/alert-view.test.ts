import { describe, expect, it } from 'vitest';
import { TOO_MANY_REQUESTS_MESSAGE } from '../api/bff';
import { createFailureView, listFailureView, renameFailureView } from './alert-view';
import {
  CREATE_FAILED,
  CREATE_INVALID,
  LIST_FAILED,
  LIST_FORBIDDEN,
  RENAME_FAILED,
  RENAME_INVALID,
  RENAME_NOT_FOUND,
  SESSION_ENDED,
  WRITE_FORBIDDEN,
  decimalsText,
  limitRefusedText,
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
