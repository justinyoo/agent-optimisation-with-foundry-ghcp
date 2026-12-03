import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { classifyCallout, promptText } from './callouts.ts';
import { parseAct, parseStep } from './headings.ts';

describe('parseAct', () => {
  it('reads English and Korean act headings', () => {
    assert.deepEqual(parseAct('Act 1: Make it work'), { number: '1', title: 'Make it work' });
    assert.deepEqual(parseAct('4막: 확장할 수 있게 만들기'), { number: '4', title: '확장할 수 있게 만들기' });
  });

  it('ignores other headings', () => {
    assert.equal(parseAct('Close: the punchline'), undefined);
    assert.equal(parseAct('Actually, one more thing'), undefined);
  });
});

describe('parseStep', () => {
  it('reads English and Korean step headings, with an optional note', () => {
    assert.deepEqual(parseStep('Step 1. Build everything'), { number: '1', note: '', title: 'Build everything' });
    assert.deepEqual(parseStep('Step 7b (optional). Try Model Router in Quality mode'), {
      number: '7b',
      note: '(optional)',
      title: 'Try Model Router in Quality mode',
    });
    assert.deepEqual(parseStep('10단계. Agent Optimizer가 지침 변경을 시도하게 하기'), {
      number: '10',
      note: '',
      title: 'Agent Optimizer가 지침 변경을 시도하게 하기',
    });
    assert.deepEqual(parseStep('7b단계(선택). Quality 모드의 Model Router 사용해 보기'), {
      number: '7b',
      note: '(선택)',
      title: 'Quality 모드의 Model Router 사용해 보기',
    });
  });

  it('ignores other headings', () => {
    assert.equal(parseStep('Steps we skip'), undefined);
    assert.equal(parseStep('Symptom'), undefined);
  });
});

describe('classifyCallout', () => {
  it('recognizes GitHub alerts', () => {
    assert.deepEqual(classifyCallout('[!NOTE]\nThis repository is based on a snapshot.'), { kind: 'alert', alert: 'note' });
    assert.deepEqual(classifyCallout('[!IMPORTANT]\nThese steps cost money.'), { kind: 'alert', alert: 'important' });
  });

  it('recognizes the labeled callouts of both languages', () => {
    assert.equal(classifyCallout('💬 Ask Copilot (optional): "Summarize it."', 'Ask Copilot (optional):').kind, 'copilot');
    assert.equal(classifyCallout('💬 Copilot에게 묻기(선택): "요약해 주세요."', 'Copilot에게 묻기(선택):').kind, 'copilot');
    assert.equal(classifyCallout('🔍 Spotlight: Insights. One answer…', 'Spotlight: Insights.').kind, 'spotlight');
    assert.equal(classifyCallout('⚙️ 주목할 기능: Agent Optimizer. …', '주목할 기능: Agent Optimizer.').kind, 'spotlight');
    assert.equal(classifyCallout('Say this: "It works."', 'Say this:').kind, 'say');
    assert.equal(classifyCallout('이런 식으로 말해 보세요: "작동하네요."', '이런 식으로 말해 보세요:').kind, 'say');
    assert.equal(classifyCallout('Storyline: Contoso is…', 'Storyline:').kind, 'storyline');
    assert.equal(classifyCallout('스토리: Contoso는…', '스토리:').kind, 'storyline');
  });

  it('treats everything else as an aside', () => {
    assert.equal(classifyCallout('Tip: run each script once.', 'Tip:').kind, 'aside');
    assert.equal(classifyCallout("Couldn't start insights run.").kind, 'aside');
  });
});

describe('promptText', () => {
  it('drops the quotes around the prompt', () => {
    assert.equal(promptText('"Summarize `findings.json`."'), 'Summarize `findings.json`.');
    assert.equal(promptText(' “요약해 주세요.” '), '요약해 주세요.');
  });
});
