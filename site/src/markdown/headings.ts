// Recognizes the act and step headings of the workshop guides in English and Korean.

export interface ActHeading {
  number: string;
  title: string;
}

export interface StepHeading {
  number: string;
  /** Parenthesized note, such as `(optional)` or `(선택)`. */
  note: string;
  title: string;
}

const ACT = /^(?:Act\s+(\d+)|(\d+)막)\s*[:：]\s*(\S.*)$/su;
const STEP_EN = /^Step\s+(\d+[a-z]?)\s*(\([^)]*\))?\s*\.\s*(\S.*)$/su;
const STEP_KO = /^(\d+[a-z]?)단계\s*(\([^)]*\))?\s*\.\s*(\S.*)$/su;

/** `Act 1: Make it work` or `1막: 작동하게 만들기`. */
export function parseAct(text: string): ActHeading | undefined {
  const match = ACT.exec(text.trim());
  return match ? { number: match[1] ?? match[2], title: match[3].trim() } : undefined;
}

/** `Step 7b (optional). Try …` or `7b단계(선택). …`. */
export function parseStep(text: string): StepHeading | undefined {
  const match = STEP_EN.exec(text.trim()) ?? STEP_KO.exec(text.trim());
  return match ? { number: match[1], note: match[2] ?? '', title: match[3].trim() } : undefined;
}

/** The length of the text before the act or step title, so the title can be split from the original nodes. */
export function prefixLength(text: string, title: string): number {
  const trimmed = text.trimStart();
  const start = text.length - trimmed.length;
  const index = trimmed.lastIndexOf(title);
  return index < 0 ? -1 : start + index;
}
