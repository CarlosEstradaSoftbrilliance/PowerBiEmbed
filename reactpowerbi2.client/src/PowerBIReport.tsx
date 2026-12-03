/* eslint-disable @typescript-eslint/no-explicit-any */
import { useEffect, useRef, useState } from 'react';
import * as pbi from 'powerbi-client';

type EmbedInfo = {
  embedUrl: string;
  reportId: string;
  datasetId: string;
  embedToken: string;
  expiration: string; // ISO
};

export default function PowerBIReport() {
  const containerRef = useRef<HTMLDivElement>(null);
  const serviceRef = useRef(
    new pbi.service.Service(pbi.factories.hpmFactory, pbi.factories.wpmpFactory, pbi.factories.routerFactory)
  );
  const [error, setError] = useState<string>('');
  const [loading, setLoading] = useState<boolean>(false);
  const timerRef = useRef<number | null>(null);

  const clearTimer = () => { if (timerRef.current) { window.clearTimeout(timerRef.current); timerRef.current = null; } };

  const scheduleRefresh = (expirationIso: string) => {
    clearTimer();
    const exp = new Date(expirationIso).getTime();
    const now = Date.now();
    const refreshIn = Math.max(0, exp - now - 60_000);
    timerRef.current = window.setTimeout(() => { void loadAndEmbed(); }, refreshIn || 1000);
  };

  const loadAndEmbed = async () => {
    setLoading(true);
    setError('');
    try {
      const resp = await fetch('http://localhost:5200/api/powerbi/embed-info');
      if (!resp.ok) throw new Error(`Status ${resp.status}`);
      const info = (await resp.json()) as EmbedInfo;

      if (containerRef.current) serviceRef.current.reset(containerRef.current);

      const config: pbi.IEmbedConfiguration = {
        type: 'report',
        id: info.reportId,
        embedUrl: info.embedUrl,
        accessToken: info.embedToken,
        tokenType: pbi.models.TokenType.Embed,
        settings: {
          panes: { filters: { visible: true } },
          background: pbi.models.BackgroundType.Transparent
        }
      };

      if (!containerRef.current) throw new Error('Container not ready');
      const embedded = serviceRef.current.embed(containerRef.current, config) as pbi.Embed;

      embedded.on('loaded', () => { /* opcional */ });
      embedded.on('rendered', () => { /* opcional */ });
      embedded.on('error', (e: any) => setError(e?.detail?.message ?? 'Render error'));

      scheduleRefresh(info.expiration);
    } catch (e: any) {
      console.error('Embed report error', e);
      setError(e?.message ?? 'Unknown error');
    } finally {
      setLoading(false);
    }
  };

  useEffect(() => {
    void loadAndEmbed();
    return () => {
      clearTimer();
      if (containerRef.current) serviceRef.current.reset(containerRef.current);
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  return (
    <div style={{ display: 'grid', gap: 8 }}>
      <h3>Reporte Power BI</h3>
      <div ref={containerRef} style={{ width: '100%', height: 700, border: '1px solid #ddd', borderRadius: 6 }} />
      {loading && <div>Cargando...</div>}
      {error && <div style={{ color: 'crimson' }}>Error: {error}</div>}
    </div>
  );
}