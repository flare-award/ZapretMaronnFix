import React, { useState } from 'react';
import { CheckCircle2, Cpu, ShieldCheck } from 'lucide-react';
import type { AppSettings } from '../types';
import { ModalBackdrop } from './ModalBackdrop';

interface Props {
  onChoose: (patch: Partial<AppSettings>) => Promise<void> | void;
}

export const EngineUpgradePrompt: React.FC<Props> = ({ onChoose }) => {
  const [busy, setBusy] = useState(false);

  const choose = async (packetEngine: 'winws' | 'winws2') => {
    setBusy(true);
    try {
      await onChoose({ packetEngine, engineUpgradePromptSeen: true });
    } finally {
      setBusy(false);
    }
  };

  return (
    <ModalBackdrop onClose={() => undefined}>
      <div className="modal-card engine-upgrade-modal" onClick={(event) => event.stopPropagation()}>
        <div className="brand-mark onboarding-icon"><Cpu size={25} /></div>
        <h2>Перейти на новый движок?</h2>
        <p>
          В новой версии доступен winws2 — актуальный движок Zapret с новыми стратегиями.
          Ваш прежний winws останется доступен, и выбор всегда можно изменить в настройках.
        </p>
        <div className="engine-choice-summary">
          <div><ShieldCheck size={17} /><span><strong>winws2</strong><small>Рекомендуется: новые стратегии и дальнейшие обновления</small></span></div>
          <div><CheckCircle2 size={17} /><span><strong>winws</strong><small>Классический вариант: оставить прежнее поведение</small></span></div>
        </div>
        <div className="engine-upgrade-actions">
          <button type="button" className="btn btn-surface" disabled={busy} onClick={() => void choose('winws')}>Оставить winws</button>
          <button type="button" className="btn btn-primary" disabled={busy} onClick={() => void choose('winws2')}><Cpu size={15} />Перейти на winws2</button>
        </div>
      </div>
    </ModalBackdrop>
  );
};
