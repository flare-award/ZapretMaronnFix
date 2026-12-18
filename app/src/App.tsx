import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  Cable,
  Shield,
  Bookmark,
  Gauge,
  SlidersHorizontal,
  ListFilter,
  Wrench,
  FileText,
  Settings,
  RotateCw,
  AlertCircle,
  CheckCircle2,
  ArrowUpCircle,
  Info,
  Search,
} from 'lucide-react';
import { api, type CreateProfilePayload } from './api';
import type {
  AppProgramUpdateResult,
  AppSettings,
  FullAppState,
  GameFilterMode,
  IpsetFilterMode,
  TestRunReport,
  UpdateCheckResult,
  UserProfile,
} from './types';
import { ConnectView } from './views/ConnectView';
import { ProfilesView } from './views/ProfilesView';
import { TestsView } from './views/TestsView';
import { FiltersView } from './views/FiltersView';
import { ListsView } from './views/ListsView';
import { HostsView } from './views/HostsView';
import { ToolsView } from './views/ToolsView';
import { UpdatesSettingsView } from './views/UpdatesSettingsView';
import { formatDuration, formatStrategyDisplayName } from './utils/metrics';
import { OnboardingWizard } from './components/OnboardingWizard';
import { EngineUpgradePrompt } from './components/EngineUpgradePrompt';

type NavTab = 'connect' | 'profiles' | 'tests' | 'filters' | 'lists' | 'hosts' | 'tools' | 'settings' | 'about';

const TAB_LABELS: Record<NavTab, string> = {
  connect: 'Подключение',
  profiles: 'Профили',
  tests: 'Тесты',
  filters: 'Фильтры',
  lists: 'Списки',
  hosts: 'Hosts',
  tools: 'Инструменты',
  settings: 'Настройки',
  about: 'О программе',
};

export const App: React.FC = () => {
  const [tab, setTab] = useState<NavTab>(() => {
    const requested = new URLSearchParams(window.location.search).get('tab');
    return requested && Object.prototype.hasOwnProperty.call(TAB_LABELS, requested) ? requested as NavTab : 'connect';
  });
  const [state, setState] = useState<FullAppState | null>(null);
  const [busy, setBusy] = useState<boolean>(false);
  const [nowMs, setNowMs] = useState<number>(() => Date.now());
  const [updateInfo, setUpdateInfo] = useState<UpdateCheckResult | null>(null);
  const [checkingUpdate, setCheckingUpdate] = useState<boolean>(false);
  const [appUpdateInfo, setAppUpdateInfo] = useState<AppProgramUpdateResult | null>(null);
  const [checkingAppUpdate, setCheckingAppUpdate] = useState<boolean>(false);
  const [settingsQuery, setSettingsQuery] = useState('');
  const settingsRef = useRef<AppSettings | null>(null);
  const initialLoadStartedRef = useRef(false);
  const [toast, setToast] = useState<{ msg: string; isError: boolean } | null>(null);

  // Lifted test history state so switching tabs never resets test results
  const [selectedHistoryFile, setSelectedHistoryFile] = useState<string>('latest');
  const [customHistoryReport, setCustomHistoryReport] = useState<TestRunReport | null>(null);

  const notify = useCallback((msg: string, isError = false) => {
    setToast({ msg, isError });
  }, []);

  const notifyWhenInactive = useCallback((title: string, body: string, targetTab: NavTab, kind: 'test' | 'app-update' | 'zapret-update') => {
    const settings = settingsRef.current;
    if (!settings?.nativeNotificationsEnabled) return;
    if (kind === 'test' && !settings.notifyTestCompleted) return;
    if (kind === 'app-update' && !settings.notifyAppUpdates) return;
    if (kind === 'zapret-update' && !settings.notifyZapretUpdates) return;
    if (document.visibilityState === 'visible' && document.hasFocus()) return;
    if (!('Notification' in window)) return;
    const show = () => {
      const notification = new Notification(title, { body, icon: '/favicon.ico' });
      notification.onclick = () => { window.focus(); setTab(targetTab); notification.close(); };
    };
    if (Notification.permission === 'granted') show();
    else if (Notification.permission === 'default') void Notification.requestPermission().then((permission) => { if (permission === 'granted') show(); });
  }, []);

  useEffect(() => {
    if (!toast) return;
    const t = setTimeout(() => setToast(null), 3800);
    return () => clearTimeout(t);
  }, [toast]);

  const refreshState = useCallback(
    async (silent = false) => {
      try {
        const next = await api.getState();
        setState(next);
        return next;
      } catch (err) {
        if (!silent) {
          notify(err instanceof Error ? err.message : String(err), true);
        }
        return null;
      }
    },
    [notify]
  );

  const handleCheckUpdate = useCallback(
    async (silent = false) => {
      setCheckingUpdate(true);
      try {
        const res = await api.checkUpdates();
        setUpdateInfo(res);
        if (silent && res.updateAvailable) notifyWhenInactive('Обновление Zapret', `Доступна новая версия Zapret v${res.latestVersion}`, 'about', 'zapret-update');
        if (!silent) {
          notify(
            res.updateAvailable
              ? `Доступна новая версия Zapret v${res.latestVersion}`
              : `Установлена актуальная версия Zapret v${res.localVersion}`
          );
        }
      } catch (err) {
        if (!silent) notify(err instanceof Error ? err.message : String(err), true);
      } finally {
        setCheckingUpdate(false);
      }
    },
    [notify, notifyWhenInactive]
  );

  const handleCheckAppUpdate = useCallback(
    async (silent = false, autoInstall = false) => {
      setCheckingAppUpdate(true);
      try {
        const res = await api.checkAppUpdate();
        setAppUpdateInfo(res);
        if (silent && res.updateAvailable) notifyWhenInactive('Обновление Zapret Control', `Доступно обновление программы #${res.latestShortSha}`, 'about', 'app-update');
        if (!silent) {
          notify(
            res.updateAvailable
              ? `Доступно обновление программы (#${res.latestShortSha})`
              : `Установлена последняя сборка программы (#${res.latestShortSha})`
          );
        }
        if (autoInstall && res.updateAvailable) {
          notify('Новая версия найдена. Запускаю автоматическое обновление...');
          await api.installAppUpdate();
        }
      } catch (err) {
        if (!silent) notify(err instanceof Error ? err.message : String(err), true);
      } finally {
        setCheckingAppUpdate(false);
      }
    },
    [notify, notifyWhenInactive]
  );

  // Initial load + optional background update check + clean post-update query param
  useEffect(() => {
    if (initialLoadStartedRef.current) return;
    initialLoadStartedRef.current = true;
    if (window.location.search.includes('updated=')) {
      window.history.replaceState(null, '', window.location.pathname);
      notify('Обновление программы успешно установлено');
    }
    refreshState().then((initial) => {
      if (initial?.settings.autoCheckUpdates) handleCheckUpdate(true);
      if (initial) {
        settingsRef.current = initial.settings;
        handleCheckAppUpdate(true, initial.settings.autoUpdateApp);
      }
    });
  }, [refreshState, handleCheckUpdate, handleCheckAppUpdate, notify]);

  useEffect(() => { settingsRef.current = state?.settings || null; }, [state?.settings]);

  useEffect(() => {
    const consume = () => void api.consumeNavigation().then(({ tab: requested }) => {
      if (requested && Object.prototype.hasOwnProperty.call(TAB_LABELS, requested)) setTab(requested as NavTab);
    }).catch(() => {});
    consume();
    window.addEventListener('focus', consume);
    return () => window.removeEventListener('focus', consume);
  }, []);

  // Live SSE subscription to /api/events for instant UI updates when files in zapret/ or tray actions change state
  useEffect(() => {
    let es: EventSource | null = null;
    try {
      es = new EventSource('/api/events');
      const onStatePush = (evt: MessageEvent) => {
        try {
          const nextState = JSON.parse(evt.data) as FullAppState;
          if (nextState && nextState.settings) {
            setState(nextState);
          }
        } catch {
          refreshState(true);
        }
      };
      es.addEventListener('state', onStatePush as EventListener);
      es.onmessage = onStatePush;
    } catch {
      // fallback if EventSource is unavailable
    }
    return () => {
      if (es) es.close();
    };
  }, [refreshState]);

  // Load selected historical report and preserve across tab navigation
  useEffect(() => {
    if (selectedHistoryFile === 'latest') {
      setCustomHistoryReport(null);
      return;
    }
    let cancelled = false;
    api
      .getTestHistoryReport(selectedHistoryFile)
      .then((rep) => {
        if (!cancelled) setCustomHistoryReport(rep);
      })
      .catch(() => {
        if (!cancelled) {
          setSelectedHistoryFile('latest');
          setCustomHistoryReport(null);
        }
      });
    return () => {
      cancelled = true;
    };
  }, [selectedHistoryFile, state?.zapretFingerprint]);

  const activeReport: TestRunReport | null = useMemo(() => {
    if (!state) return null;
    if (state.testJob.running && state.testJob.results.length > 0) {
      return {
        fileName: 'live-run',
        timestamp: state.testJob.startedAt ? new Date(state.testJob.startedAt).toISOString() : null,
        strategies: state.testJob.results,
      };
    }
    if (selectedHistoryFile !== 'latest' && customHistoryReport) {
      return customHistoryReport;
    }
    return state.latestTestRun || null;
  }, [state, selectedHistoryFile, customHistoryReport]);

  useEffect(() => {
    const selectedTheme = state?.settings.theme || 'dark';
    const media = window.matchMedia('(prefers-color-scheme: light)');
    const applyAppearance = () => {
      document.documentElement.dataset.theme = selectedTheme === 'system'
        ? (media.matches ? 'light' : 'dark')
        : selectedTheme;
      document.documentElement.dataset.accent = state?.settings.accent || 'blue';
      document.documentElement.dataset.density = state?.settings.density || 'standard';
    };
    applyAppearance();
    media.addEventListener?.('change', applyAppearance);
    return () => media.removeEventListener?.('change', applyAppearance);
  }, [state?.settings.theme, state?.settings.accent, state?.settings.density]);

  // Uptime clock tick only when running
  useEffect(() => {
    if (!state?.runtime.running) return;
    const id = setInterval(() => setNowMs(Date.now()), 1000);
    return () => clearInterval(id);
  }, [state?.runtime.running]);

  // Poll active benchmark progress as a fallback if SSE is temporarily unavailable.
  useEffect(() => {
    if (!state?.testJob.running && !state?.steamSpeedJob.running) return;
    const id = setInterval(() => {
      api
        .getState()
        .then((next) => setState(next))
        .catch(() => {});
    }, 550);
    return () => clearInterval(id);
  }, [state?.testJob.running, state?.steamSpeedJob.running]);

  const handleTogglePower = async () => {
    if (!state) return;
    setBusy(true);
    try {
      if (state.runtime.running) {
        const next = await api.stopRunner();
        setState(next);
        notify('Обход остановлен');
      } else {
        const next = await api.startRunner(state.settings.selectedStrategy);
        setState(next);
        setNowMs(Date.now());
        notify(`Стратегия "${formatStrategyDisplayName(state.settings.selectedStrategy, state.settings.shortStrategyNames)}" запущена`);
      }
    } catch (err) {
      notify(err instanceof Error ? err.message : String(err), true);
    } finally {
      setBusy(false);
    }
  };

  const handleSelectStrategy = async (fileName: string, runImmediately = false) => {
    if (!state) return;
    setBusy(true);
    try {
      if (runImmediately) {
        const next = await api.startRunner(fileName);
        setState(next);
        setNowMs(Date.now());
        notify(`Запущена стратегия "${formatStrategyDisplayName(fileName, state.settings.shortStrategyNames)}"`);
      } else {
        const next = await api.updateSettings({ selectedStrategy: fileName });
        setState(next);
      }
    } catch (err) {
      notify(err instanceof Error ? err.message : String(err), true);
    } finally {
      setBusy(false);
    }
  };

  const handleActivateProfile = async (profileId: string, startNow = false) => {
    if (!state) return;
    setBusy(true);
    try {
      const next = await api.activateProfile(profileId, startNow);
      setState(next);
      if (startNow) setNowMs(Date.now());
      const found = next.profiles.find((p) => p.id === profileId);
      notify(
        startNow
          ? `Профиль "${found?.name || profileId}" применён и запущен`
          : `Активирован профиль "${found?.name || profileId}"`
      );
    } catch (err) {
      notify(err instanceof Error ? err.message : String(err), true);
    } finally {
      setBusy(false);
    }
  };

  const handleCreateProfile = async (payload: CreateProfilePayload): Promise<boolean> => {
    setBusy(true);
    try {
      const next = await api.createProfile(payload);
      setState(next);
      notify(`Профиль "${payload.name}" сохранён`);
      return true;
    } catch (err) {
      notify(err instanceof Error ? err.message : String(err), true);
      return false;
    } finally {
      setBusy(false);
    }
  };

  const handleUpdateProfile = async (id: string, payload: Partial<UserProfile>): Promise<boolean> => {
    setBusy(true);
    try {
      const next = await api.updateProfile(id, payload);
      setState(next);
      notify('Профиль обновлён');
      return true;
    } catch (err) {
      notify(err instanceof Error ? err.message : String(err), true);
      return false;
    } finally {
      setBusy(false);
    }
  };

  const handleDeleteProfile = async (id: string) => {
    setBusy(true);
    try {
      const next = await api.deleteProfile(id);
      setState(next);
      notify('Профиль удалён');
    } catch (err) {
      notify(err instanceof Error ? err.message : String(err), true);
    } finally {
      setBusy(false);
    }
  };

  const handleSaveGameFilter = async (payload: {
    mode?: GameFilterMode;
    tcpRange?: string;
    udpRange?: string;
  }) => {
    setBusy(true);
    try {
      const next = await api.setGameFilter(payload);
      setState(next);
      notify('Параметры Game Filter обновлены');
    } catch (err) {
      notify(err instanceof Error ? err.message : String(err), true);
    } finally {
      setBusy(false);
    }
  };

  const handleSetIpsetMode = async (mode: IpsetFilterMode) => {
    setBusy(true);
    try {
      const next = await api.setIpsetMode(mode);
      setState(next);
      notify(`Режим IPSet переключён на ${mode.toUpperCase()}`);
    } catch (err) {
      notify(err instanceof Error ? err.message : String(err), true);
    } finally {
      setBusy(false);
    }
  };

  const handleUpdateRemoteIpset = async () => {
    setBusy(true);
    try {
      const res = await api.updateRemoteIpset();
      setState(res.state);
      notify(`База подсетей IPSet обновлена (${res.updatedEntries} записей)`);
    } catch (err) {
      notify(err instanceof Error ? err.message : String(err), true);
    } finally {
      setBusy(false);
    }
  };

  const handleSetActiveFake = async (target: 'discord' | 'game', binFileName: string) => {
    setBusy(true);
    try {
      const next = await api.setActiveFake(target, binFileName);
      setState(next);
      notify(`Активный пакет ${target === 'discord' ? 'Discord' : 'Game'} заменён на ${binFileName}`);
    } catch (err) {
      notify(err instanceof Error ? err.message : String(err), true);
    } finally {
      setBusy(false);
    }
  };

  const handleStartTests = async (
    strategiesList?: string[],
    categories?: string[],
    mode: 'standard' | 'express' = 'standard'
  ) => {
    try {
      setSelectedHistoryFile('latest');
      await api.startTests({ strategies: strategiesList, categories, mode });
      await refreshState();
      notify(mode === 'express' ? 'Запущен экспресс-подбор стратегий' : 'Запущено тестирование стратегий');
    } catch (err) {
      notify(err instanceof Error ? err.message : String(err), true);
    }
  };

  const handleToggleFavoriteStrategy = async (fileName: string) => {
    if (!state) return;
    const currentFavs = state.settings.favoriteStrategies || [];
    const exists = currentFavs.includes(fileName);
    const nextFavs = exists ? currentFavs.filter((f) => f !== fileName) : [...currentFavs, fileName];
    try {
      const next = await api.updateSettings({ favoriteStrategies: nextFavs });
      setState(next);
    } catch (err) {
      notify(err instanceof Error ? err.message : String(err), true);
    }
  };

  const handleStopTests = async () => {
    try {
      await api.stopTests();
      await refreshState();
      notify('Тестирование остановлено');
    } catch (err) {
      notify(err instanceof Error ? err.message : String(err), true);
    }
  };

  const handleUpdateSettings = async (patch: Partial<AppSettings>) => {
    setBusy(true);
    try {
      const next = await api.updateSettings(patch);
      setState(next);
      if (patch.skippedZapretVersion) {
        setUpdateInfo((current) => current ? {
          ...current,
          localVersion: patch.skippedZapretVersion || current.localVersion,
          updateAvailable: false,
        } : current);
      }
      notify('Настройки сохранены');
    } catch (err) {
      notify(err instanceof Error ? err.message : String(err), true);
    } finally {
      setBusy(false);
    }
  };

  if (!state) {
    return (
      <div
        style={{
          height: '100vh',
          display: 'flex',
          alignItems: 'center',
          justifyContent: 'center',
          color: 'var(--m3-text-secondary)',
          gap: '10px',
        }}
      >
        <RotateCw size={18} />
        <span>Инициализация Zapret Control...</span>
      </div>
    );
  }

  const activeProfile =
    state.profiles.find((p) => p.id === state.activeProfileId) || state.profiles[0] || null;

  const navItems: Array<{
    id: NavTab;
    label: string;
    icon: React.ReactNode;
    badge?: string;
    showUpdateIcon?: boolean;
  }> = [
    {
      id: 'connect',
      label: TAB_LABELS.connect,
      icon: <Cable size={17} strokeWidth={1.9} />,
      badge: String(state.strategies.length),
    },
    {
      id: 'tests',
      label: TAB_LABELS.tests,
      icon: <Gauge size={17} strokeWidth={1.9} />,
      badge: state.testJob.running ? `${state.testJob.progressPct}%` : undefined,
    },
    {
      id: 'filters',
      label: TAB_LABELS.filters,
      icon: <SlidersHorizontal size={17} strokeWidth={1.9} />,
    },
    {
      id: 'profiles',
      label: TAB_LABELS.profiles,
      icon: <Bookmark size={17} strokeWidth={1.9} />,
    },
    {
      id: 'lists',
      label: TAB_LABELS.lists,
      icon: <ListFilter size={17} strokeWidth={1.9} />,
      badge: String(state.listsMeta.length),
    },
    {
      id: 'hosts',
      label: TAB_LABELS.hosts,
      icon: <FileText size={17} strokeWidth={1.9} />,
    },
    {
      id: 'tools',
      label: TAB_LABELS.tools,
      icon: <Wrench size={17} strokeWidth={1.9} />,
    },
    {
      id: 'settings',
      label: TAB_LABELS.settings,
      icon: <Settings size={17} strokeWidth={1.9} />,
    },
    {
      id: 'about',
      label: TAB_LABELS.about,
      icon: <Info size={17} strokeWidth={1.9} />,
      showUpdateIcon: Boolean(updateInfo?.updateAvailable || appUpdateInfo?.updateAvailable),
    },
  ];

  return (
    <div className="app-shell">
      {/* Left Navigation Drawer */}
      <aside className="sidebar">
        <div className="brand-header">
          <div className="brand-mark">
            <Shield size={18} strokeWidth={2} />
          </div>
          <div className="brand-meta">
            <div className="brand-title">Zapret Control</div>
            <div className="brand-sub">v{state.appVersion}</div>
          </div>
        </div>

        <nav className="nav-list">
          {navItems.map((item) => (
            <button
              key={item.id}
              type="button"
              className={`nav-item ${tab === item.id ? 'active' : ''}`}
              onClick={() => {
                if (tab !== item.id && document.body.dataset.unsavedEditor === 'true' && !window.confirm('Есть несохранённые изменения. Перейти без сохранения?')) return;
                setTab(item.id);
              }}
            >
              {item.icon}
              <span className="nav-item-label">{item.label}</span>
              {item.badge && <span className="nav-badge">{item.badge}</span>}
              {item.showUpdateIcon && (
                <span
                  className="nav-update-icon"
                  title={
                    appUpdateInfo?.updateAvailable
                      ? `Доступно обновление программы (#${appUpdateInfo.latestShortSha})`
                      : updateInfo?.updateAvailable
                        ? `Доступна новая версия Zapret v${updateInfo.latestVersion}`
                        : 'Доступно обновление'
                  }
                >
                  <ArrowUpCircle size={14} strokeWidth={2.1} />
                </span>
              )}
            </button>
          ))}
        </nav>

        <div className="sidebar-footer">
          <div className="status-inline">
            <span
              className={`status-dot ${
                state.testJob.running || state.steamSpeedJob.running
                  ? 'testing'
                  : state.runtime.running
                    ? 'active'
                    : ''
              }`}
            />
            <span
              style={{
                fontWeight: 600,
                fontSize: '12.5px',
                whiteSpace: 'nowrap',
                overflow: 'hidden',
                textOverflow: 'ellipsis',
              }}
            >
              {state.steamSpeedJob.running
                ? 'Тест скорости'
                : state.testJob.running
                  ? 'Идёт проверка'
                  : state.runtime.running
                  ? 'Запущен'
                  : 'Остановлен'}
            </span>
          </div>
          <div
            className="mono"
            style={{
              fontSize: '11.5px',
              color: 'var(--m3-text-secondary)',
              whiteSpace: 'nowrap',
              overflow: 'hidden',
              textOverflow: 'ellipsis',
            }}
          >
            {state.runtime.running && state.runtime.activeStrategy
              ? `${formatStrategyDisplayName(state.runtime.activeStrategy, state.settings.shortStrategyNames)} / ${formatDuration(state.runtime.startedAt, nowMs)}`
              : formatStrategyDisplayName(state.settings.selectedStrategy, state.settings.shortStrategyNames)}
          </div>
          <div
            style={{
              fontSize: '11px',
              color: 'var(--m3-text-muted)',
              whiteSpace: 'nowrap',
              overflow: 'hidden',
              textOverflow: 'ellipsis',
            }}
          >
            Профиль: {activeProfile ? activeProfile.name : 'Основной'}
          </div>
        </div>
      </aside>

      {/* Right Main Area */}
      <main className="main-area">
        <header className={`topbar ${tab === 'settings' ? 'topbar-with-search' : ''}`}>
          <div className="topbar-titles">
            <h1 className="page-title">{TAB_LABELS[tab]}</h1>
          </div>
          {tab === 'settings' && (
            <div className="input-wrap topbar-settings-search">
              <Search size={16} className="input-icon" />
              <input className="m3-input with-icon" value={settingsQuery} onChange={(event) => setSettingsQuery(event.target.value)} placeholder="Найти настройку" aria-label="Поиск по настройкам" />
            </div>
          )}
          {tab === 'settings' && <div className="topbar-search-spacer" aria-hidden="true" />}
        </header>

        <div className={`scroll-content ${tab === 'connect' ? 'connect-viewport-locked' : ''}`}>
          {tab === 'connect' && (
            <ConnectView
              state={state}
              activeReport={activeReport}
              nowMs={nowMs}
              busy={busy}
              onTogglePower={handleTogglePower}
              onSelectStrategy={handleSelectStrategy}
              onToggleFavorite={handleToggleFavoriteStrategy}
              onSelectProfile={(profileId) => handleActivateProfile(profileId, false)}
              onQuickGameMode={(mode) => handleSaveGameFilter({ mode })}
              onQuickIpsetMode={handleSetIpsetMode}
              onRunQuickTest={(strats) => handleStartTests(strats)}
              onStateUpdated={setState}
              onNotify={notify}
              onNavigate={(nextTab) => setTab(nextTab as NavTab)}
            />
          )}

          {tab === 'profiles' && (
            <ProfilesView
              state={state}
              busy={busy}
              onActivateProfile={handleActivateProfile}
              onCreateProfile={handleCreateProfile}
              onUpdateProfile={handleUpdateProfile}
              onDeleteProfile={handleDeleteProfile}
              onNotify={notify}
            />
          )}

          {tab === 'tests' && (
            <TestsView
              state={state}
              activeReport={activeReport}
              selectedHistoryFile={selectedHistoryFile}
              onSelectHistoryFile={setSelectedHistoryFile}
              busy={busy}
              onStartTests={(cats, mode, strategyFiles) => handleStartTests(strategyFiles, cats, mode)}
              onStopTests={handleStopTests}
              onApplyStrategy={handleSelectStrategy}
            />
          )}

          {tab === 'filters' && (
            <FiltersView
              state={state}
              busy={busy}
              onSaveGameFilter={handleSaveGameFilter}
              onSetIpsetMode={handleSetIpsetMode}
              onUpdateRemoteIpset={handleUpdateRemoteIpset}
              onSetActiveFake={handleSetActiveFake}
            />
          )}

          {tab === 'lists' && (
            <ListsView state={state} onStateUpdated={setState} onNotify={notify} />
          )}

          {tab === 'hosts' && <HostsView onNotify={notify} />}

          {tab === 'tools' && (
            <ToolsView state={state} onStateUpdated={setState} onNotify={notify} />
          )}

          {tab === 'settings' && (
            <UpdatesSettingsView
              mode="settings"
              state={state}
              updateInfo={updateInfo}
              checkingUpdate={checkingUpdate}
              onCheckUpdate={() => handleCheckUpdate(false)}
              appUpdateInfo={appUpdateInfo}
              checkingAppUpdate={checkingAppUpdate}
              onCheckAppUpdate={() => handleCheckAppUpdate(false)}
              onUpdateInfoLoaded={setUpdateInfo}
              onUpdateSettings={handleUpdateSettings}
              onStateUpdated={setState}
              onNotify={notify}
              settingsQuery={settingsQuery}
            />
          )}

          {tab === 'about' && (
            <UpdatesSettingsView
              mode="about"
              state={state}
              updateInfo={updateInfo}
              checkingUpdate={checkingUpdate}
              onCheckUpdate={() => handleCheckUpdate(false)}
              appUpdateInfo={appUpdateInfo}
              checkingAppUpdate={checkingAppUpdate}
              onCheckAppUpdate={() => handleCheckAppUpdate(false)}
              onUpdateInfoLoaded={setUpdateInfo}
              onUpdateSettings={handleUpdateSettings}
              onStateUpdated={setState}
              onNotify={notify}
            />
          )}
        </div>
      </main>

      {!state.settings.onboardingCompleted && (
        <OnboardingWizard state={state} onUpdateSettings={handleUpdateSettings} onNotify={notify} />
      )}

      {state.settings.onboardingCompleted && !state.settings.engineUpgradePromptSeen && (
        <EngineUpgradePrompt onChoose={handleUpdateSettings} />
      )}

      {toast && (
        <div className={`toast-banner ${toast.isError ? 'error' : ''}`}>
          {toast.isError ? (
            <AlertCircle size={16} />
          ) : (
            <CheckCircle2 size={16} color="var(--m3-success)" />
          )}
          <span>{toast.msg}</span>
        </div>
      )}
    </div>
  );
};
