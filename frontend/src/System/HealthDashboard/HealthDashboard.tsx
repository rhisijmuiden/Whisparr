import { useQueryClient } from '@tanstack/react-query';
import classNames from 'classnames';
import React, { useCallback } from 'react';
import { useDispatch, useSelector } from 'react-redux';
import AppState from 'App/State/AppState';
import Alert from 'Components/Alert';
import Icon from 'Components/Icon';
import Label from 'Components/Label';
import Link from 'Components/Link/Link';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import PageToolbar from 'Components/Page/Toolbar/PageToolbar';
import PageToolbarButton from 'Components/Page/Toolbar/PageToolbarButton';
import PageToolbarSection from 'Components/Page/Toolbar/PageToolbarSection';
import useApiQuery from 'Helpers/Hooks/useApiQuery';
import { icons, kinds } from 'Helpers/Props';
import { testAllIndexers } from 'Store/Actions/settingsActions';
import formatBytes from 'Utilities/Number/formatBytes';
import getErrorMessage from 'Utilities/Object/getErrorMessage';
import translate from 'Utilities/String/translate';
import styles from './HealthDashboard.css';

type DashboardState = 'ok' | 'warning' | 'error' | 'disabled';

interface FolderHealth {
  path: string;
  kind: string;
  exists: boolean;
  readable: boolean;
  writable: boolean;
  freeSpace?: number;
  totalSpace?: number;
  state: DashboardState;
  message?: string;
}

interface DiskHealth {
  path: string;
  label?: string;
  freeSpace: number;
  totalSpace: number;
  usedPercent: number;
  state: DashboardState;
}

interface ProviderHealth {
  id: number;
  name: string;
  implementation: string;
  protocol: string;
  enabled: boolean;
  features: string[];
  mostRecentFailure?: string;
  disabledTill?: string;
  state: DashboardState;
}

interface HealthCheckItem {
  source: string;
  type: 'ok' | 'notice' | 'warning' | 'error';
  message: string;
}

interface AutoImportProblem {
  id: number;
  path: string;
  status: 'waiting' | 'imported' | 'noMatch' | 'rejected' | 'failed';
  reason?: string;
  message?: string;
  lastAttempt: string;
}

interface AutoImportHealth {
  folders: number;
  imported: number;
  waiting: number;
  noMatch: number;
  rejected: number;
  failed: number;
  state: DashboardState;
  recentProblems: AutoImportProblem[];
}

interface Dashboard {
  generatedAt: string;
  overall: DashboardState;
  folders: FolderHealth[];
  disks: DiskHealth[];
  indexers: ProviderHealth[];
  downloadClients: ProviderHealth[];
  checks: HealthCheckItem[];
  autoImport?: AutoImportHealth;
}

function fileName(path: string) {
  const parts = path.split(/[\\/]/);

  return parts[parts.length - 1] || path;
}

const PATH = '/system/healthdashboard';

const STATE_LABELS: Record<DashboardState, string> = {
  ok: 'HealthStateOk',
  warning: 'HealthStateWarning',
  error: 'HealthStateError',
  disabled: 'Disabled',
};

function stateDot(state: DashboardState) {
  return classNames(styles.dot, styles[state]);
}

function checkState(type: HealthCheckItem['type']): DashboardState {
  if (type === 'error' || type === 'warning') {
    return type;
  }

  return 'ok';
}

function barColor(percent: number) {
  if (percent >= 97) {
    return 'var(--dangerColor)';
  }

  if (percent >= 90) {
    return 'var(--warningColor)';
  }

  return 'var(--successColor)';
}

function YesNo({ ok, label }: { ok: boolean; label: string }) {
  return (
    <Label kind={ok ? kinds.SUCCESS : kinds.DANGER}>
      <Icon name={ok ? icons.CHECK : icons.DANGER} /> {label}
    </Label>
  );
}

function ProviderRows({
  items,
  emptyText,
}: {
  items: ProviderHealth[];
  emptyText: string;
}) {
  if (!items.length) {
    return <div className={styles.empty}>{emptyText}</div>;
  }

  return (
    <>
      {items.map((item) => (
        <div key={item.id} className={styles.row}>
          <span className={stateDot(item.state)} />
          <div className={styles.rowMain}>
            <div className={styles.rowTitle}>{item.name}</div>
            <div className={styles.rowSub}>
              {item.implementation} · {item.protocol}
              {item.disabledTill
                ? ` · ${translate('DisabledUntil', {
                    date: new Date(item.disabledTill).toLocaleString(),
                  })}`
                : null}
              {!item.disabledTill && item.mostRecentFailure
                ? ` · ${translate('LastFailure', {
                    date: new Date(item.mostRecentFailure).toLocaleString(),
                  })}`
                : null}
            </div>
            {item.features.length ? (
              <div className={styles.chips}>
                {item.features.map((f) => (
                  <Label key={f} kind={kinds.INFO}>
                    {translate(f)}
                  </Label>
                ))}
              </div>
            ) : null}
          </div>
          <div className={styles.rowSide}>
            {translate(STATE_LABELS[item.state])}
          </div>
        </div>
      ))}
    </>
  );
}

function HealthDashboard() {
  const dispatch = useDispatch();
  const queryClient = useQueryClient();
  const isTestingAll = useSelector(
    (state: AppState) => state.settings.indexers.isTestingAll
  );

  const { data, isFetching, error } = useApiQuery<Dashboard>({
    path: PATH,
    queryOptions: {
      refetchInterval: 60 * 1000,
    },
  });

  const handleRefreshPress = useCallback(() => {
    queryClient.invalidateQueries({ queryKey: [PATH] });
  }, [queryClient]);

  const handleTestIndexersPress = useCallback(() => {
    dispatch(testAllIndexers());
    setTimeout(() => queryClient.invalidateQueries({ queryKey: [PATH] }), 5000);
  }, [dispatch, queryClient]);

  const overall = data?.overall ?? 'ok';
  const problems = data
    ? data.folders.filter((f) => f.state === 'error' || f.state === 'warning')
        .length +
      data.indexers.filter((i) => i.state === 'error' || i.state === 'warning')
        .length +
      data.downloadClients.filter(
        (c) => c.state === 'error' || c.state === 'warning'
      ).length +
      data.checks.filter((c) => c.type === 'error' || c.type === 'warning')
        .length +
      (data.autoImport?.failed ?? 0)
    : 0;

  return (
    <PageContent title={translate('HealthDashboard')}>
      <PageToolbar>
        <PageToolbarSection>
          <PageToolbarButton
            label={translate('Refresh')}
            iconName={icons.REFRESH}
            isSpinning={isFetching}
            onPress={handleRefreshPress}
          />
          <PageToolbarButton
            label={translate('TestAllIndexers')}
            iconName={icons.HEALTH}
            isSpinning={isTestingAll}
            onPress={handleTestIndexersPress}
          />
        </PageToolbarSection>
      </PageToolbar>

      <PageContentBody>
        {isFetching && !data ? <LoadingIndicator /> : null}

        {error ? (
          <Alert kind={kinds.DANGER}>{getErrorMessage(error)}</Alert>
        ) : null}

        {data ? (
          <>
            <div
              className={classNames(
                styles.hero,
                overall === 'error' && styles.heroError,
                overall === 'warning' && styles.heroWarning,
                (overall === 'ok' || overall === 'disabled') && styles.heroOk
              )}
            >
              <Icon
                name={overall === 'ok' ? icons.CHECK_CIRCLE : icons.WARNING}
                size={36}
              />
              <div>
                <div className={styles.heroTitle}>
                  {overall === 'ok'
                    ? translate('HealthAllGood')
                    : translate('HealthProblemsFound', { count: problems })}
                </div>
                <div className={styles.heroSubtitle}>
                  {translate('LastChecked', {
                    date: new Date(data.generatedAt).toLocaleString(),
                  })}
                </div>
              </div>
            </div>

            <div className={styles.grid}>
              <div className={styles.panel}>
                <div className={styles.panelHeader}>
                  <span>
                    <Icon name={icons.FOLDER} />{' '}
                    {translate('FolderPermissions')}
                  </span>
                  <Link to="/settings/mediamanagement">
                    <Icon name={icons.SETTINGS} />
                  </Link>
                </div>

                {data.folders.map((folder) => {
                  const freeSpace = folder.freeSpace ?? null;
                  const hasSpace = freeSpace !== null;
                  const used =
                    folder.totalSpace && freeSpace !== null
                      ? Math.round(
                          ((folder.totalSpace - freeSpace) * 100) /
                            folder.totalSpace
                        )
                      : null;

                  return (
                    <div
                      key={`${folder.kind}-${folder.path}`}
                      className={styles.row}
                    >
                      <span className={stateDot(folder.state)} />
                      <div className={styles.rowMain}>
                        <div className={styles.rowTitle} title={folder.path}>
                          {folder.path}
                        </div>
                        <div className={styles.rowSub}>
                          {translate(`FolderKind${folder.kind}`)}
                          {folder.message
                            ? ` · ${translate(folder.message)}`
                            : null}
                        </div>
                        {folder.exists ? (
                          <div className={styles.chips}>
                            <YesNo
                              ok={folder.readable}
                              label={translate('Readable')}
                            />
                            <YesNo
                              ok={folder.writable}
                              label={translate('Writable')}
                            />
                          </div>
                        ) : null}
                        {used === null ? null : (
                          <div className={styles.bar}>
                            <div
                              className={styles.barFill}
                              style={{
                                width: `${used}%`,
                                backgroundColor: barColor(used),
                              }}
                            />
                          </div>
                        )}
                      </div>
                      <div className={styles.rowSide}>
                        {hasSpace
                          ? translate('FreeSpaceOf', {
                              free: formatBytes(folder.freeSpace) || '0 B',
                              total: formatBytes(folder.totalSpace ?? 0),
                            })
                          : null}
                      </div>
                    </div>
                  );
                })}
              </div>

              <div className={styles.panel}>
                <div className={styles.panelHeader}>
                  <span>
                    <Icon name={icons.DRIVE} /> {translate('DiskSpace')}
                  </span>
                </div>

                {data.disks.length ? (
                  data.disks.map((disk) => (
                    <div key={disk.path} className={styles.row}>
                      <span className={stateDot(disk.state)} />
                      <div className={styles.rowMain}>
                        <div className={styles.rowTitle} title={disk.path}>
                          {disk.label
                            ? `${disk.label} (${disk.path})`
                            : disk.path}
                        </div>
                        <div className={styles.bar}>
                          <div
                            className={styles.barFill}
                            style={{
                              width: `${disk.usedPercent}%`,
                              backgroundColor: barColor(disk.usedPercent),
                            }}
                          />
                        </div>
                      </div>
                      <div className={styles.rowSide}>
                        {translate('FreeSpaceOf', {
                          free: formatBytes(disk.freeSpace) || '0 B',
                          total: formatBytes(disk.totalSpace),
                        })}
                      </div>
                    </div>
                  ))
                ) : (
                  <div className={styles.empty}>
                    {translate('NoDisksFound')}
                  </div>
                )}
              </div>

              <div className={styles.panel}>
                <div className={styles.panelHeader}>
                  <span>
                    <Icon name={icons.SEARCH} /> {translate('Indexers')}
                  </span>
                  <Link to="/settings/indexers">
                    <Icon name={icons.SETTINGS} />
                  </Link>
                </div>
                <ProviderRows
                  items={data.indexers}
                  emptyText={translate('NoIndexersFound')}
                />
              </div>

              <div className={styles.panel}>
                <div className={styles.panelHeader}>
                  <span>
                    <Icon name={icons.DOWNLOADING} />{' '}
                    {translate('DownloadClients')}
                  </span>
                  <Link to="/settings/downloadclients">
                    <Icon name={icons.SETTINGS} />
                  </Link>
                </div>
                <ProviderRows
                  items={data.downloadClients}
                  emptyText={translate('NoDownloadClientsFound')}
                />
              </div>

              <div className={classNames(styles.panel, styles.fullWidth)}>
                <div className={styles.panelHeader}>
                  <span>
                    <Icon name={icons.FOLDER_OPEN} /> {translate('AutoImport')}
                  </span>
                  <Link to="/activity/autoimport">
                    <Icon name={icons.SETTINGS} />
                  </Link>
                </div>

                {data.autoImport && data.autoImport.folders ? (
                  <>
                    <div className={styles.row}>
                      <span className={stateDot(data.autoImport.state)} />
                      <div className={styles.rowMain}>
                        <div className={styles.chips}>
                          <Label kind={kinds.SUCCESS}>
                            {data.autoImport.imported}{' '}
                            {translate('WatchFolderStatusImported')}
                          </Label>
                          <Label kind={kinds.INFO}>
                            {data.autoImport.waiting}{' '}
                            {translate('WatchFolderStatusWaiting')}
                          </Label>
                          <Label kind={kinds.WARNING}>
                            {data.autoImport.noMatch + data.autoImport.rejected}{' '}
                            {translate('WatchFolderNotImported')}
                          </Label>
                          <Label kind={kinds.DANGER}>
                            {data.autoImport.failed}{' '}
                            {translate('WatchFolderStatusFailed')}
                          </Label>
                        </div>
                      </div>
                    </div>

                    {data.autoImport.recentProblems.map((item) => (
                      <div key={item.id} className={styles.row}>
                        <span
                          className={stateDot(
                            item.status === 'failed' ? 'error' : 'warning'
                          )}
                        />
                        <div className={styles.rowMain}>
                          <div className={styles.rowTitle} title={item.path}>
                            {fileName(item.path)}
                          </div>
                          <div className={styles.rowSub}>
                            {item.reason ? translate(item.reason) : null}
                            {item.message && item.status !== 'noMatch'
                              ? ` · ${item.message}`
                              : null}
                          </div>
                        </div>
                        <div className={styles.rowSide}>
                          {new Date(item.lastAttempt).toLocaleString()}
                        </div>
                      </div>
                    ))}
                  </>
                ) : (
                  <div className={styles.empty}>
                    {translate('NoWatchFolders')}{' '}
                    <Link to="/activity/autoimport">
                      {translate('AddWatchFolder')}
                    </Link>
                  </div>
                )}
              </div>

              <div className={classNames(styles.panel, styles.fullWidth)}>
                <div className={styles.panelHeader}>
                  <span>
                    <Icon name={icons.HEALTH} /> {translate('Health')}
                  </span>
                  <Link to="/system/status">
                    <Icon name={icons.INFO} />
                  </Link>
                </div>

                {data.checks.length ? (
                  data.checks.map((check, index) => (
                    <div
                      key={`${check.source}-${index}`}
                      className={styles.row}
                    >
                      <span className={stateDot(checkState(check.type))} />
                      <div className={styles.rowMain}>{check.message}</div>
                    </div>
                  ))
                ) : (
                  <div className={styles.empty}>
                    {translate('NoIssuesWithYourConfiguration')}
                  </div>
                )}
              </div>
            </div>
          </>
        ) : null}
      </PageContentBody>
    </PageContent>
  );
}

export default HealthDashboard;
