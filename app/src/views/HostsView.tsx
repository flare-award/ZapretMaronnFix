import React, { useEffect, useState } from 'react';
import { FileText, FolderOpen, RefreshCw, RotateCcw, Save } from 'lucide-react';
import { api } from '../api';

interface HostsViewProps {
  onNotify: (message: string, isError?: boolean) => void;
}

export const HostsView: React.FC<HostsViewProps> = ({ onNotify }) => {
  const [content, setContent] = useState('');
  const [savedContent, setSavedContent] = useState('');
  const [filePath, setFilePath] = useState('');
  const [busy, setBusy] = useState(false);
  const [backups, setBackups] = useState<Array<{ fileName: string; createdAt: string; sizeBytes: number }>>([]);
  const isDirty = content !== savedContent;

  const load = async () => {
    const result = await api.getSystemHosts();
    setContent(result.content);
    setSavedContent(result.content);
    setFilePath(result.path);
  };

  useEffect(() => {
    load().catch((error) => onNotify(error instanceof Error ? error.message : String(error), true));
    api.getHostsBackups().then((result) => setBackups(result.backups)).catch(() => {});
  }, []);

  useEffect(() => {
    const warn = (event: BeforeUnloadEvent) => { if (isDirty) event.preventDefault(); };
    document.body.dataset.unsavedEditor = isDirty ? 'true' : 'false';
    window.addEventListener('beforeunload', warn);
    return () => { window.removeEventListener('beforeunload', warn); delete document.body.dataset.unsavedEditor; };
  }, [isDirty]);

  const run = async (action: () => Promise<{ content?: string; path?: string }>, message: string) => {
    setBusy(true);
    try {
      const result = await action();
      if (typeof result.content === 'string') {
        setContent(result.content);
        setSavedContent(result.content);
      }
      if (result.path) setFilePath(result.path);
      api.getHostsBackups().then((response) => setBackups(response.backups)).catch(() => {});
      onNotify(message);
    } catch (error) {
      onNotify(error instanceof Error ? error.message : String(error), true);
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="content-container">
      <div className="m3-card" style={{ display: 'flex', flexDirection: 'column', gap: 14 }}>
        <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 12, flexWrap: 'wrap' }}>
          <div>
            <div style={{ display: 'flex', alignItems: 'center', gap: 8, fontWeight: 650 }}>
              <FileText size={17} color="var(--m3-primary)" />
              Системный hosts
            </div>
            <div className="mono" style={{ marginTop: 4, fontSize: 11.5, color: 'var(--m3-text-muted)' }}>{filePath}</div>
          </div>
          <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
            <button className="btn btn-surface" disabled={busy} onClick={() => run(api.openSystemHostsLocation, 'Папка hosts открыта')}>
              <FolderOpen size={14} /> Открыть расположение
            </button>
            <button className="btn btn-tonal" disabled={busy} onClick={() => run(api.updateSystemHosts, 'Официальные записи hosts обновлены')}>
              <RefreshCw size={14} /> Обновить из Zapret
            </button>
            <button className="btn btn-primary" disabled={busy || content === savedContent} onClick={() => run(() => api.saveSystemHosts(content), 'Файл hosts сохранён')}>
              <Save size={14} /> Сохранить
            </button>
          </div>
        </div>
        <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 10, flexWrap: 'wrap' }}>
          <div style={{ fontSize: 12, color: 'var(--m3-text-secondary)' }}>
            Официальные записи добавляются в отдельный управляемый блок. Перед сохранением автоматически создаётся копия.
          </div>
          {backups.length > 0 && (
            <label style={{ display: 'flex', alignItems: 'center', gap: 7, fontSize: 12 }}>
              <RotateCcw size={14} /> Восстановить:
              <select className="m3-input" style={{ height: 32 }} defaultValue="" onChange={(event) => {
                const fileName = event.target.value;
                event.target.value = '';
                if (fileName && (!isDirty || window.confirm('Несохранённые изменения будут потеряны. Продолжить?'))) {
                  void run(() => api.restoreHostsBackup(fileName), 'Резервная копия Hosts восстановлена');
                }
              }}>
                <option value="" disabled>Выберите копию</option>
                {backups.map((backup) => <option key={backup.fileName} value={backup.fileName}>{new Date(backup.createdAt).toLocaleString('ru-RU')}</option>)}
              </select>
            </label>
          )}
        </div>
        <div className="m3-textarea-shell">
          <textarea className="m3-textarea mono" style={{ minHeight: 430 }} value={content} onChange={(event) => setContent(event.target.value)} spellCheck={false} />
        </div>
      </div>
    </div>
  );
};
