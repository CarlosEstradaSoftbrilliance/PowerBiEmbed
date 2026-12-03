import { Component, ElementRef, OnDestroy, OnInit, ViewChild } from '@angular/core';
import * as pbi from 'powerbi-client';

interface EmbedInfo {
  embedUrl: string;
  reportId: string;
  datasetId: string;
  embedToken: string;
  expiration: string; // ISO string from backend
}


@Component({
  selector: 'app-powerbi',
  templateUrl: './powerbi.component.html',
  styleUrls: ['./powerbi.component.css']
})
export class PowerbiComponent implements OnInit,OnDestroy {
  @ViewChild('reportContainer', { static: true }) container!: ElementRef<HTMLDivElement>;


  powerbiService = new pbi.service.Service(pbi.factories.hpmFactory, pbi.factories.wpmpFactory, pbi.factories.routerFactory);

  constructor() { }

  embedInfo: EmbedInfo | null = null;
  private embeddedReport: pbi.Embed | null = null;
  loading = false;
  error = '';
  private tokenRefreshTimer: any = null;

  ngOnInit(): void {
    this.loadAndEmbed();
  }

  ngOnDestroy(): void {
    this.clearRefreshTimer();
    if (this.embeddedReport) {
      this.powerbiService.reset(this.container.nativeElement);
      this.embeddedReport = null;
    }
  }

  private decodeJwt(token: string): any {
    try {
      const payload = token.split('.')[1];
      const json = atob(payload.replace(/-/g, '+').replace(/_/g, '/'));
      return JSON.parse(decodeURIComponent(escape(json)));
    } catch {
      return null;
    }
  }

  private async loadAndEmbed(): Promise<void> {
    this.loading = true;
    this.error = '';
    try {
      const resp = await fetch('http://localhost:5200/api/powerbi/embed-info', { credentials: 'include' });
      //const resp = await fetch('http://localhost:5200/api/powerbi/embed-info' );
      if (!resp.ok) throw new Error(`Status ${resp.status}`);
      const data = await resp.json() as EmbedInfo;
      console.log('embed-info from backend:', data);
      console.log('decoded embed token:', this.decodeJwt(data.embedToken));

      this.embedInfo = data;
      this.embedReport(data);
      this.scheduleTokenRefresh(data.expiration);
    } catch (err: any) {
      console.error('Error loading embed-info', err)
      this.error = err?.message ?? 'Unknown error';
    } finally {
      this.loading = false;
    }
  }

  private embedReport(info: EmbedInfo): void {
    try {

    this.powerbiService.reset(this.container.nativeElement);

    const config: pbi.IEmbedConfiguration = {
      type: 'report',
      tokenType: pbi.models.TokenType.Embed,
      accessToken: info.embedToken,
      embedUrl: info.embedUrl,
      id: info.reportId,
      permissions: pbi.models.Permissions.All,
      settings: {
        panes: { filters: { visible: true } },
        background: pbi.models.BackgroundType.Transparent
      }
    };
    console.log('embedding with config', { id: info.reportId, embedUrl: info.embedUrl });
    this.embeddedReport = this.powerbiService.embed(this.container.nativeElement, config) as pbi.Embed;
    this.embeddedReport.on('loaded', () => console.log('report loaded'));
    this.embeddedReport.on('rendered', () => console.log('report rendered'));
    this.embeddedReport.on('error', (event: any) => {
      console.error('PowerBI SDK error', event);
      this.error = event?.detail?.message ?? 'Render error';
    });
    } catch (e) {
      console.error('embedReport error', e);
      this.error = (e as Error).message ?? 'Embed failed';
    }
  }

  refreshEmbed(): void {
    this.loadAndEmbed();
  }

  private scheduleTokenRefresh(expirationIso: string): void {
    this.clearRefreshTimer();
    try {
      const exp = new Date(expirationIso).getTime();
      const now = Date.now();
      const msUntilExp = Math.max(0, exp - now);
      const refreshBeforeMs = 60 * 1000; // refrescar 60s antes de expirar
      const refreshIn = Math.max(0, msUntilExp - refreshBeforeMs);

      // Si la expiración ya está cerca o pasada, refrescar inmediatamente
      if (refreshIn === 0) {
        this.tokenRefreshTimer = setTimeout(() => this.loadAndEmbed(), 1000);
      } else {
        this.tokenRefreshTimer = setTimeout(() => this.loadAndEmbed(), refreshIn);
      }
    } catch (e) {
      // En caso de formato inesperado, no programar el refresco
      console.warn('No se pudo programar token refresh', e);
    }
  }

  private clearRefreshTimer(): void {
    if (this.tokenRefreshTimer) {
      clearTimeout(this.tokenRefreshTimer);
      this.tokenRefreshTimer = null;
    }
  }




}
