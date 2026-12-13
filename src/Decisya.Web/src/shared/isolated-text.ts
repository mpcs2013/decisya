// The one helper for a plain-text sink that cannot hold an element (G3 T417-02, M417-01 b): the
// label of an <option>. Member text is isolated from its surroundings: the bidirectional controls
// that could end the isolate early or reorder the text around it are removed, then the result is
// wrapped in a first-strong isolate (U+2068 ... U+2069). Pure; imports nothing.

const BIDI_CONTROLS = /[؜‎‏‪-‮⁦-⁩]/g;

export const FIRST_STRONG_ISOLATE = '⁨';
export const POP_DIRECTIONAL_ISOLATE = '⁩';

export function isolatedText(text: string): string {
  return `${FIRST_STRONG_ISOLATE}${text.replace(BIDI_CONTROLS, '')}${POP_DIRECTIONAL_ISOLATE}`;
}
