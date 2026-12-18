import React, { useEffect, useState } from 'react';
import { CheckCircle2, ChevronLeft, ChevronRight, FolderCheck, Gauge, ShieldCheck } from 'lucide-react';
import { api } from '../api';
import type { AppSettings, DiagnosticCheck, FullAppState } from '../types';
import { ModalBackdrop } from './ModalBackdrop';

interface Props {
  state: FullAppState;
  onUpdateSettings: (patch: Partial<AppSettings>) => Promise<void> | void;
  onNotify: (message: string, isError?: boolean) => void;
}

export const OnboardingWizard: React.FC<Props> = ({ state, onUpdateSettings, onNotify }) => {
  const [step, setStep] = useState(0);
  const [checks, setChecks] = useState<DiagnosticCheck[]>([]);
  const [checking, setChecking] = useState(false);

  useEffect(() => {
    if (step !== 1 || checks.length) return;
    setChecking(true);
    api.getDiagnostics().then((result) => setChecks(result.checks)).catch(() => setChecks([])).finally(() => setChecking(false));
  }, [step, checks.length]);

  const finish = async () => {
    await onUpdateSettings({ onboardingCompleted: true });
    onNotify('Первичная настройка завершена');
  };

  const pages = [
    <div key="welcome" className="onboarding-page">
      <div className="brand-mark onboarding-icon"><ShieldCheck size={26} /></div>
      <h2>Добро пожаловать в Zapret Control</h2>
      <p>Программа запускает стратегии напрямую, управляет списками и помогает подобрать рабочий вариант без установки службы.</p>
      <div className="onboarding-summary"><span>Zapret</span><strong>v{state.zapretInfo.localVersion}</strong><span>Стратегии</span><strong>{state.strategies.length}</strong></div>
    </div>,
    <div key="check" className="onboarding-page">
      <div className="brand-mark onboarding-icon"><FolderCheck size={26} /></div>
      <h2>Проверка установки</h2>
      <p>{checking ? 'Проверяем обязательные компоненты...' : 'Проверены движок, WinDivert, папка и системные условия.'}</p>
      <div className="onboarding-checks">
        {checks.slice(0, 5).map((item) => <div key={item.id}><CheckCircle2 size={15} color={item.status === 'error' ? 'var(--m3-danger)' : item.status === 'warn' ? 'var(--m3-warn)' : 'var(--m3-success)'} /><span>{item.title}</span><small>{item.detail}</small></div>)}
      </div>
    </div>,
    <div key="ready" className="onboarding-page">
      <div className="brand-mark onboarding-icon"><Gauge size={26} /></div>
      <h2>Всё готово</h2>
      <p>Начните с подключения или откройте «Тесты», чтобы сравнить стратегии по вашим сервисам. Все параметры можно изменить позже.</p>
      <label className="onboarding-option"><input type="checkbox" checked={state.settings.autoStartStrategyOnLaunch} onChange={(e) => onUpdateSettings({ autoStartStrategyOnLaunch: e.target.checked })} /><span>Включать выбранную стратегию при запуске программы</span></label>
    </div>,
  ];

  return <ModalBackdrop onClose={() => void finish()}>
    <div className="modal-card onboarding-modal" onClick={(e) => e.stopPropagation()}>
      {pages[step]}
      <div className="onboarding-footer">
        <button className="btn btn-surface" disabled={step === 0} onClick={() => setStep((value) => value - 1)}><ChevronLeft size={15} />Назад</button>
        <div className="onboarding-dots">{pages.map((_, index) => <span key={index} className={index === step ? 'active' : ''} />)}</div>
        {step < pages.length - 1 ? <button className="btn btn-primary" onClick={() => setStep((value) => value + 1)}>Далее<ChevronRight size={15} /></button> : <button className="btn btn-primary" onClick={() => void finish()}><CheckCircle2 size={15} />Начать работу</button>}
      </div>
    </div>
  </ModalBackdrop>;
};
