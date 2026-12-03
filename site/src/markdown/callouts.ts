// Sorts the blockquotes of the workshop guides into the callout styles the site draws.

export const ALERT_TYPES = ['note', 'tip', 'important', 'warning', 'caution'] as const;
export type AlertType = (typeof ALERT_TYPES)[number];

export type CalloutKind = 'alert' | 'copilot' | 'spotlight' | 'say' | 'storyline' | 'aside';

export interface CalloutClass {
  kind: CalloutKind;
  alert?: AlertType;
}

/** A GitHub alert marker, such as `[!NOTE]`, with the whitespace that follows it. */
export const ALERT_MARKER = /^\s*\[!(NOTE|TIP|IMPORTANT|WARNING|CAUTION)\][ \t]*\r?\n?/i;

const SPOTLIGHT_EMOJI = /^(?:🔍|📏|🔀|⚙\uFE0F?)/u;
const SAY = /^(?:Say this|이런 식으로 말해 보세요)\s*:?$/;
const STORYLINE = /^(?:Storyline|스토리)\s*:?$/;
const SPOTLIGHT_LABEL = /^(?:Spotlight|주목할 기능)\s*:/;

/**
 * @param text The text of the blockquote's first paragraph.
 * @param label The text of the bold label that opens that paragraph, after any emoji, if there is one.
 */
export function classifyCallout(text: string, label?: string): CalloutClass {
  const start = text.trimStart();
  const alert = ALERT_MARKER.exec(start);
  if (alert) {
    return { kind: 'alert', alert: alert[1].toLowerCase() as AlertType };
  }

  if (start.startsWith('💬')) {
    return { kind: 'copilot' };
  }

  const trimmedLabel = label?.trim() ?? '';
  if (SPOTLIGHT_EMOJI.test(start) || SPOTLIGHT_LABEL.test(trimmedLabel)) {
    return { kind: 'spotlight' };
  }

  if (SAY.test(trimmedLabel)) {
    return { kind: 'say' };
  }

  if (STORYLINE.test(trimmedLabel)) {
    return { kind: 'storyline' };
  }

  return { kind: 'aside' };
}

/** The prompt of an Ask Copilot callout: its italic text without the surrounding quotes. */
export function promptText(emphasis: string): string {
  return emphasis.trim().replace(/^["“]/, '').replace(/["”]$/, '').trim();
}
