import { useQueryClient } from '@tanstack/react-query';
import classNames from 'classnames';
import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { useDispatch, useSelector } from 'react-redux';
import * as commandNames from 'Commands/commandNames';
import Alert from 'Components/Alert';
import FormGroup from 'Components/Form/FormGroup';
import FormInputGroup from 'Components/Form/FormInputGroup';
import FormLabel from 'Components/Form/FormLabel';
import Icon from 'Components/Icon';
import Label from 'Components/Label';
import Button from 'Components/Link/Button';
import Link from 'Components/Link/Link';
import SpinnerButton from 'Components/Link/SpinnerButton';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import ConfirmModal from 'Components/Modal/ConfirmModal';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import PageToolbar from 'Components/Page/Toolbar/PageToolbar';
import PageToolbarButton from 'Components/Page/Toolbar/PageToolbarButton';
import PageToolbarSection from 'Components/Page/Toolbar/PageToolbarSection';
import useApiMutation from 'Helpers/Hooks/useApiMutation';
import useApiQuery from 'Helpers/Hooks/useApiQuery';
import usePrevious from 'Helpers/Hooks/usePrevious';
import { icons, inputTypes, kinds } from 'Helpers/Props';
import { executeCommand } from 'Store/Actions/commandActions';
import createCommandExecutingSelector from 'Store/Selectors/createCommandExecutingSelector';
import { InputChanged } from 'typings/inputs';
import formatBytes from 'Utilities/Number/formatBytes';
import getErrorMessage from 'Utilities/Object/getErrorMessage';
import translate from 'Utilities/String/translate';
import LearnedRules, { RULES_PATH } from './LearnedRules';
import requestApi, { apiHeaders } from './requestApi';
import ReviewPanel, { ConfidenceBadge } from './ReviewPanel';
import styles from './AutoImport.css';

type ImportMode = 'move' | 'copy';

type MonitorType =
  | 'all'
  | 'future'
  | 'missing'
  | 'existing'
  | 'firstSeason'
  | 'latestSeason'
  | 'none';

type ItemStatus =
  | 'waiting'
  | 'imported'
  | 'noMatch'
  | 'rejected'
  | 'failed'
  | 'needsReview'
  | 'preview'
  | 'inLibrary';

type StatusFilter = 'problems' | 'all' | ItemStatus;

interface WatchFolder {
  id: number;
  path: string;
  enabled: boolean;
  importMode: ImportMode;
  cleanUpFolders: boolean;
  autoAddSites: boolean;
  importMovies: boolean;
  autoAddRootFolderPath?: string;
  autoAddQualityProfileId: number;
  autoAddMonitor: MonitorType;
  dryRun: boolean;
  minimumConfidence: number;
  lastScan?: string;
  lastScanError?: string;
  lastScanDetail?: string;
  exists: boolean;
  readable: boolean;
  writable: boolean;
  problem?: string;
  imported: number;
  waiting: number;
  noMatch: number;
  rejected: number;
  failed: number;
  needsReview: number;
  preview: number;
  inLibrary: number;
}

interface WatchFolderItem {
  id: number;
  watchFolderId: number;
  watchFolderPath?: string;
  path: string;
  relativePath: string;
  size: number;
  status: ItemStatus;
  reason?: string;
  message?: string;
  matchedBy?: string;
  seriesId?: number;
  seriesTitle?: string;
  seriesTitleSlug?: string;
  attempts: number;
  firstSeen: string;
  lastAttempt: string;
  confidence?: number;
  episodeId?: number;
  candidateCount: number;
}

interface WatchFolderForm {
  id?: number;
  path: string;
  enabled: boolean;
  importMode: ImportMode;
  cleanUpFolders: boolean;
  autoAddSites: boolean;
  importMovies: boolean;
  autoAddRootFolderPath?: string;
  autoAddQualityProfileId: number;
  autoAddMonitor: MonitorType;
  dryRun: boolean;
  minimumConfidence: number;
}

const FOLDERS_PATH = '/watchfolder';
const ITEMS_PATH = '/watchfolder/items';

const EMPTY_FORM: WatchFolderForm = {
  path: '',
  enabled: true,
  importMode: 'move',
  cleanUpFolders: true,
  autoAddSites: true,
  importMovies: false,
  autoAddRootFolderPath: '',
  autoAddQualityProfileId: 0,
  autoAddMonitor: 'existing',
  dryRun: false,
  minimumConfidence: 80,
};

const STATUS_STATE: Record<ItemStatus, 'ok' | 'info' | 'warning' | 'error'> = {
  imported: 'ok',
  waiting: 'info',
  noMatch: 'warning',
  rejected: 'warning',
  failed: 'error',
  needsReview: 'info',
  preview: 'info',
  inLibrary: 'ok',
};

const STATUS_LABEL: Record<ItemStatus, string> = {
  imported: 'WatchFolderStatusImported',
  waiting: 'WatchFolderStatusWaiting',
  noMatch: 'WatchFolderStatusNoMatch',
  rejected: 'WatchFolderStatusRejected',
  failed: 'WatchFolderStatusFailed',
  needsReview: 'WatchFolderStatusNeedsReview',
  preview: 'WatchFolderStatusPreview',
  inLibrary: 'WatchFolderStatusInLibrary',
};

const FILTERS: StatusFilter[] = [
  'needsReview',
  'problems',
  'all',
  'preview',
  'imported',
  'waiting',
  'noMatch',
  'rejected',
  'failed',
  'inLibrary',
];

const SAME_VIDEO = 'WatchFolderReasonSameVideo';

function describeMatch(matchedBy?: string) {
  if (!matchedBy) {
    return null;
  }

  if (matchedBy.startsWith('AutoAdded:')) {
    return translate('WatchFolderMatchedByAutoAdded', {
      name: matchedBy.substring(10),
    });
  }

  if (matchedBy.startsWith('Folder:')) {
    return translate('WatchFolderMatchedByFolder', {
      folder: matchedBy.substring(7),
    });
  }

  return translate(`WatchFolderMatchedBy${matchedBy}`);
}

function describeTried(message?: string) {
  if (!message) {
    return null;
  }

  return message
    .split(message.includes('\n') ? '\n' : ', ')
    .map((step) =>
      step.startsWith('Folder:')
        ? `"${step.substring(7)}"`
        : translate(`WatchFolderMatchedBy${step}`)
    )
    .join(' · ');
}

function folderState(folder: WatchFolder) {
  if (!folder.enabled) {
    return 'disabled';
  }

  if (folder.problem) {
    return 'error';
  }

  if (folder.lastScanError || folder.failed) {
    return 'warning';
  }

  return 'ok';
}

function filterLabel(filter: StatusFilter) {
  if (filter === 'problems') {
    return translate('WatchFolderProblems');
  }

  if (filter === 'all') {
    return translate('All');
  }

  return translate(STATUS_LABEL[filter]);
}

function ItemDetail({ item }: { item: WatchFolderItem }) {
  if (!item.message) {
    return null;
  }

  if (item.status === 'noMatch') {
    return (
      <div className={styles.itemDetail}>
        {translate('WatchFolderTried')}: {describeTried(item.message)}
      </div>
    );
  }

  return <div className={styles.itemDetail}>{item.message}</div>;
}

function AccessChip({ ok, label }: { ok: boolean; label: string }) {
  return (
    <Label kind={ok ? kinds.SUCCESS : kinds.DANGER}>
      <Icon name={ok ? icons.CHECK : icons.DANGER} /> {label}
    </Label>
  );
}

function AutoImport() {
  const dispatch = useDispatch();
  const queryClient = useQueryClient();

  const [form, setForm] = useState<WatchFolderForm | null>(null);
  const [filter, setFilter] = useState<StatusFilter>('problems');
  const [reasonFilter, setReasonFilter] = useState<string | null>(null);
  const [findingId, setFindingId] = useState<number | null>(null);
  const [duplicatesToRemove, setDuplicatesToRemove] = useState<number[]>([]);
  const [isRemoving, setIsRemoving] = useState(false);
  const [pendingId, setPendingId] = useState<number | null>(null);

  const isScanning = useSelector(
    createCommandExecutingSelector(commandNames.WATCH_FOLDER_SCAN)
  );
  const wasScanning = usePrevious(isScanning);

  const folders = useApiQuery<WatchFolder[]>({
    path: FOLDERS_PATH,
    queryOptions: { refetchInterval: 30 * 1000 },
  });

  const items = useApiQuery<WatchFolderItem[]>({
    path: ITEMS_PATH,
    queryOptions: { refetchInterval: 30 * 1000 },
  });

  const refresh = useCallback(() => {
    queryClient.invalidateQueries({ queryKey: [FOLDERS_PATH] });
    queryClient.invalidateQueries({ queryKey: [ITEMS_PATH] });
  }, [queryClient]);

  const refreshAll = useCallback(() => {
    refresh();
    queryClient.invalidateQueries({ queryKey: [RULES_PATH] });
  }, [refresh, queryClient]);

  useEffect(() => {
    if (wasScanning && !isScanning) {
      refresh();
    }
  }, [wasScanning, isScanning, refresh]);

  const saveMutation = useApiMutation<WatchFolder, WatchFolderForm>({
    path: form?.id ? `${FOLDERS_PATH}/${form.id}` : FOLDERS_PATH,
    method: form?.id ? 'PUT' : 'POST',
    mutationOptions: {
      onSuccess: () => {
        setForm(null);
        refresh();
      },
    },
  });

  const [deleteError, setDeleteError] = useState<string | null>(null);

  const handleScan = useCallback(
    (force: boolean) => {
      dispatch(executeCommand({ name: commandNames.WATCH_FOLDER_SCAN, force }));
    },
    [dispatch]
  );

  const handleScanPress = useCallback(() => handleScan(false), [handleScan]);
  const handleRetryAllPress = useCallback(() => handleScan(true), [handleScan]);

  const request = useCallback(async (path: string, method: string) => {
    await requestApi(path, { method });
  }, []);

  const handleDelete = useCallback(
    async (id: number) => {
      setPendingId(id);
      setDeleteError(null);

      try {
        await request(`${FOLDERS_PATH}/${id}`, 'DELETE');
      } catch (e) {
        setDeleteError(e instanceof Error ? e.message : String(e));
      } finally {
        setPendingId(null);
        refresh();
      }
    },
    [request, refresh]
  );

  const handleRetryItem = useCallback(
    async (id: number) => {
      setPendingId(id);

      try {
        await request(`${ITEMS_PATH}/${id}`, 'DELETE');
        handleScan(false);
      } catch (e) {
        setDeleteError(e instanceof Error ? e.message : String(e));
      } finally {
        setPendingId(null);
        refresh();
      }
    },
    [request, refresh, handleScan]
  );

  const handleRemoveDuplicates = useCallback(async () => {
    setIsRemoving(true);
    setDeleteError(null);

    const errors: string[] = [];

    for (const id of duplicatesToRemove) {
      try {
        await request(`${ITEMS_PATH}/${id}/file`, 'DELETE');
      } catch (e) {
        const file = items.data?.find((i) => i.id === id)?.relativePath ?? id;
        errors.push(`${file}: ${e instanceof Error ? e.message : String(e)}`);
      }
    }

    setIsRemoving(false);
    setDuplicatesToRemove([]);
    setDeleteError(errors.length ? errors.join('\n') : null);
    refresh();
  }, [duplicatesToRemove, items.data, request, refresh]);

  const handleCancelRemove = useCallback(() => setDuplicatesToRemove([]), []);

  const handleFilterPress = useCallback((value: StatusFilter) => {
    setFilter(value);
    setReasonFilter(null);
  }, []);

  const handleToggleEnabled = useCallback(
    async (folder: WatchFolder) => {
      setPendingId(folder.id);

      try {
        await requestApi(`${FOLDERS_PATH}/${folder.id}`, {
          method: 'PUT',
          headers: apiHeaders(true),
          body: JSON.stringify({ ...folder, enabled: !folder.enabled }),
        });
      } catch (e) {
        setDeleteError(e instanceof Error ? e.message : String(e));
      } finally {
        setPendingId(null);
        refresh();
      }
    },
    [refresh]
  );

  const handleFormChange = useCallback(
    ({ name, value }: InputChanged<unknown>) => {
      setForm((current) => (current ? { ...current, [name]: value } : current));
    },
    []
  );

  const handleAddPress = useCallback(() => {
    saveMutation.reset();
    setForm({ ...EMPTY_FORM });
  }, [saveMutation]);

  const handleCancelPress = useCallback(() => {
    setForm(null);
  }, []);

  const handleSavePress = useCallback(() => {
    if (form) {
      saveMutation.mutate(form);
    }
  }, [form, saveMutation]);

  const importModeOptions = useMemo(
    () => [
      { key: 'move', value: translate('WatchFolderModeMove') },
      { key: 'copy', value: translate('WatchFolderModeCopy') },
    ],
    []
  );

  const statusItems = useMemo(() => {
    const all = items.data ?? [];

    if (filter === 'all') {
      return all;
    }

    if (filter === 'problems') {
      return all.filter(
        (i) =>
          i.status === 'failed' ||
          i.status === 'needsReview' ||
          i.status === 'noMatch' ||
          i.status === 'rejected'
      );
    }

    return all.filter((i) => i.status === filter);
  }, [items.data, filter]);

  // How many files share a reason, so a long list reads as a few causes
  const reasons = useMemo(() => {
    const counts = new Map<string, number>();

    statusItems.forEach(({ status, reason }) => {
      if (reason && status !== 'imported') {
        counts.set(reason, (counts.get(reason) ?? 0) + 1);
      }
    });

    return Array.from(counts.entries()).sort((a, b) => b[1] - a[1]);
  }, [statusItems]);

  const activeReason = reasons.some(([reason]) => reason === reasonFilter)
    ? reasonFilter
    : null;

  const filteredItems = useMemo(
    () =>
      activeReason
        ? statusItems.filter((i) => i.reason === activeReason)
        : statusItems,
    [statusItems, activeReason]
  );

  const duplicateIds = useMemo(
    () =>
      (items.data ?? [])
        .filter((i) => i.status === 'inLibrary' && i.reason === SAME_VIDEO)
        .map((i) => i.id),
    [items.data]
  );

  const totals = useMemo(() => {
    const list = folders.data ?? [];

    return list.reduce(
      (acc, f) => ({
        imported: acc.imported + f.imported,
        waiting: acc.waiting + f.waiting,
        review: acc.review + f.needsReview,
        problems: acc.problems + f.noMatch + f.rejected + f.failed,
      }),
      { imported: 0, waiting: 0, review: 0, problems: 0 }
    );
  }, [folders.data]);

  const validationErrors = useMemo(() => {
    const error = saveMutation.error;

    if (!error || error.statusCode !== 400) {
      return [];
    }

    return ((error.statusBody ?? []) as { errorMessage: string }[]).map(
      (f) => f.errorMessage
    );
  }, [saveMutation.error]);

  return (
    <PageContent title={translate('AutoImport')}>
      <PageToolbar>
        <PageToolbarSection>
          <PageToolbarButton
            label={translate('WatchFolderScanNow')}
            iconName={icons.REFRESH}
            isSpinning={isScanning}
            isDisabled={!folders.data?.length}
            onPress={handleScanPress}
          />
          <PageToolbarButton
            label={translate('WatchFolderRetryAll')}
            iconName={icons.RESTART}
            isDisabled={isScanning || !folders.data?.length}
            onPress={handleRetryAllPress}
          />
          <PageToolbarButton
            label={translate('AddWatchFolder')}
            iconName={icons.ADD}
            onPress={handleAddPress}
          />
        </PageToolbarSection>
      </PageToolbar>

      <PageContentBody>
        <div className={styles.hero}>
          <Icon name={icons.FOLDER_OPEN} size={34} />
          <div className={styles.heroText}>
            <div className={styles.heroTitle}>{translate('AutoImport')}</div>
            <div className={styles.heroSubtitle}>
              {translate('AutoImportDescription')}
            </div>
          </div>
          <div className={styles.stats}>
            <div className={styles.stat}>
              <span className={styles.statValue}>{totals.imported}</span>
              <span>{translate('WatchFolderStatusImported')}</span>
            </div>
            <div className={styles.stat}>
              <span className={styles.statValue}>{totals.waiting}</span>
              <span>{translate('WatchFolderStatusWaiting')}</span>
            </div>
            <div className={styles.stat}>
              <span className={styles.statValue}>{totals.review}</span>
              <span>{translate('WatchFolderStatusNeedsReview')}</span>
            </div>
            <div className={styles.stat}>
              <span className={styles.statValue}>{totals.problems}</span>
              <span>{translate('WatchFolderProblems')}</span>
            </div>
          </div>
        </div>

        {deleteError ? (
          <Alert kind={kinds.DANGER} className={styles.errorList}>
            {deleteError}
          </Alert>
        ) : null}

        {form ? (
          <section className={styles.formCard}>
            <h2 className={styles.sectionTitle}>
              {form.id
                ? translate('EditWatchFolder')
                : translate('AddWatchFolder')}
            </h2>

            <FormGroup>
              <FormLabel>{translate('Path')}</FormLabel>
              <FormInputGroup
                type={inputTypes.PATH}
                includeFiles={false}
                name="path"
                value={form.path}
                helpText={translate('WatchFolderPathHelpText')}
                onChange={handleFormChange}
              />
            </FormGroup>

            <FormGroup>
              <FormLabel>{translate('WatchFolderImportMode')}</FormLabel>
              <FormInputGroup
                type={inputTypes.SELECT}
                name="importMode"
                values={importModeOptions}
                value={form.importMode}
                helpText={translate('WatchFolderImportModeHelpText')}
                onChange={handleFormChange}
              />
            </FormGroup>

            <FormGroup>
              <FormLabel>{translate('WatchFolderCleanUp')}</FormLabel>
              <FormInputGroup
                type={inputTypes.CHECK}
                name="cleanUpFolders"
                value={form.cleanUpFolders}
                helpText={translate('WatchFolderCleanUpHelpText')}
                onChange={handleFormChange}
              />
            </FormGroup>

            <FormGroup>
              <FormLabel>{translate('WatchFolderAutoAddSites')}</FormLabel>
              <FormInputGroup
                type={inputTypes.CHECK}
                name="autoAddSites"
                value={form.autoAddSites}
                helpText={translate('WatchFolderAutoAddSitesHelpText')}
                onChange={handleFormChange}
              />
            </FormGroup>

            <FormGroup>
              <FormLabel>{translate('WatchFolderImportMovies')}</FormLabel>
              <FormInputGroup
                type={inputTypes.CHECK}
                name="importMovies"
                value={form.importMovies ?? false}
                helpText={translate('WatchFolderImportMoviesHelpText')}
                onChange={handleFormChange}
              />
            </FormGroup>

            {form.autoAddSites || form.importMovies ? (
              <>
                <FormGroup>
                  <FormLabel>{translate('RootFolder')}</FormLabel>
                  <FormInputGroup
                    type={inputTypes.ROOT_FOLDER_SELECT}
                    name="autoAddRootFolderPath"
                    value={form.autoAddRootFolderPath ?? ''}
                    includeMissingValue={true}
                    helpText={translate('WatchFolderAutoAddRootFolderHelpText')}
                    onChange={handleFormChange}
                  />
                </FormGroup>

                <FormGroup>
                  <FormLabel>{translate('QualityProfile')}</FormLabel>
                  <FormInputGroup
                    type={inputTypes.QUALITY_PROFILE_SELECT}
                    name="autoAddQualityProfileId"
                    value={form.autoAddQualityProfileId}
                    helpText={translate(
                      'WatchFolderAutoAddQualityProfileHelpText'
                    )}
                    onChange={handleFormChange}
                  />
                </FormGroup>
              </>
            ) : null}

            {form.autoAddSites ? (
              <FormGroup>
                <FormLabel>{translate('WatchFolderAutoAddMonitor')}</FormLabel>
                <FormInputGroup
                  type={inputTypes.MONITOR_EPISODES_SELECT}
                  name="autoAddMonitor"
                  value={form.autoAddMonitor}
                  helpText={translate('WatchFolderAutoAddMonitorHelpText')}
                  onChange={handleFormChange}
                />
              </FormGroup>
            ) : null}

            <FormGroup>
              <FormLabel>{translate('WatchFolderMinimumConfidence')}</FormLabel>
              <FormInputGroup
                type={inputTypes.NUMBER}
                name="minimumConfidence"
                value={form.minimumConfidence}
                min={0}
                max={100}
                unit="%"
                helpText={translate('WatchFolderMinimumConfidenceHelpText')}
                onChange={handleFormChange}
              />
            </FormGroup>

            <FormGroup>
              <FormLabel>{translate('WatchFolderDryRun')}</FormLabel>
              <FormInputGroup
                type={inputTypes.CHECK}
                name="dryRun"
                value={form.dryRun}
                helpText={translate('WatchFolderDryRunHelpText')}
                onChange={handleFormChange}
              />
            </FormGroup>

            <FormGroup>
              <FormLabel>{translate('Enabled')}</FormLabel>
              <FormInputGroup
                type={inputTypes.CHECK}
                name="enabled"
                value={form.enabled}
                onChange={handleFormChange}
              />
            </FormGroup>

            {validationErrors.length ? (
              <Alert kind={kinds.DANGER}>
                {validationErrors.map((e) => (
                  <div key={e}>{e}</div>
                ))}
              </Alert>
            ) : null}

            {saveMutation.error && !validationErrors.length ? (
              <Alert kind={kinds.DANGER}>
                {getErrorMessage(saveMutation.error)}
              </Alert>
            ) : null}

            <div className={styles.formActions}>
              <Button onPress={handleCancelPress}>{translate('Cancel')}</Button>
              <SpinnerButton
                kind={kinds.PRIMARY}
                isSpinning={saveMutation.isPending}
                isDisabled={!form.path}
                onPress={handleSavePress}
              >
                {translate('Save')}
              </SpinnerButton>
            </div>
          </section>
        ) : null}

        <section className={styles.section}>
          <div className={styles.sectionHeader}>
            <h2 className={styles.sectionTitle}>{translate('WatchFolders')}</h2>
          </div>

          {folders.isFetching && !folders.data ? <LoadingIndicator /> : null}

          {folders.error ? (
            <Alert kind={kinds.DANGER}>{getErrorMessage(folders.error)}</Alert>
          ) : null}

          {folders.data && !folders.data.length ? (
            <div className={styles.empty}>
              <Icon name={icons.FOLDER} size={28} />
              <div>{translate('NoWatchFolders')}</div>
              <Button kind={kinds.PRIMARY} onPress={handleAddPress}>
                <Icon name={icons.ADD} /> {translate('AddWatchFolder')}
              </Button>
            </div>
          ) : null}

          <div className={styles.folderGrid}>
            {(folders.data ?? []).map((folder) => {
              const problem = folder.problem ?? folder.lastScanError;
              const state = folderState(folder);

              return (
                <div key={folder.id} className={styles.folderCard}>
                  <div className={styles.folderHeader}>
                    <span className={classNames(styles.dot, styles[state])} />
                    <div className={styles.folderPath} title={folder.path}>
                      {folder.path}
                    </div>
                    <Label
                      kind={
                        folder.importMode === 'move'
                          ? kinds.INFO
                          : kinds.DEFAULT
                      }
                    >
                      {translate(
                        folder.importMode === 'move'
                          ? 'WatchFolderModeMove'
                          : 'WatchFolderModeCopy'
                      )}
                    </Label>
                  </div>

                  <div className={styles.chips}>
                    {folder.dryRun ? (
                      <Label kind={kinds.WARNING}>
                        <Icon name={icons.VIEW} />{' '}
                        {translate('WatchFolderDryRun')}
                      </Label>
                    ) : null}
                    {folder.autoAddSites ? (
                      <Label kind={kinds.SUCCESS}>
                        <Icon name={icons.ADD} />{' '}
                        {translate('WatchFolderAutoAddOn')}
                      </Label>
                    ) : null}
                    {folder.importMovies ? (
                      <Label kind={kinds.SUCCESS}>
                        <Icon name={icons.MOVIES} />{' '}
                        {translate('WatchFolderImportMoviesOn')}
                      </Label>
                    ) : null}
                    <AccessChip
                      ok={folder.exists}
                      label={translate('Exists')}
                    />
                    {folder.exists ? (
                      <>
                        <AccessChip
                          ok={folder.readable}
                          label={translate('Readable')}
                        />
                        <AccessChip
                          ok={folder.writable || folder.importMode === 'copy'}
                          label={translate('Writable')}
                        />
                      </>
                    ) : null}
                  </div>

                  {problem ? (
                    <div className={styles.problem}>
                      <Icon name={icons.WARNING} /> {translate(problem)}
                      {folder.lastScanDetail && !folder.problem ? (
                        <div className={styles.problemDetail}>
                          {folder.lastScanDetail}
                        </div>
                      ) : null}
                    </div>
                  ) : null}

                  <div className={styles.counters}>
                    <span className={styles.counterOk}>
                      {folder.imported} {translate('WatchFolderStatusImported')}
                    </span>
                    <span className={styles.counterInfo}>
                      {folder.waiting} {translate('WatchFolderStatusWaiting')}
                    </span>
                    <span className={styles.counterWarning}>
                      {folder.noMatch + folder.rejected}{' '}
                      {translate('WatchFolderNotImported')}
                    </span>
                    <span className={styles.counterError}>
                      {folder.failed} {translate('WatchFolderStatusFailed')}
                    </span>
                    {folder.needsReview ? (
                      <span className={styles.counterInfo}>
                        {folder.needsReview}{' '}
                        {translate('WatchFolderStatusNeedsReview')}
                      </span>
                    ) : null}
                    {folder.inLibrary ? (
                      <span className={styles.counterOk}>
                        {folder.inLibrary}{' '}
                        {translate('WatchFolderStatusInLibrary')}
                      </span>
                    ) : null}
                  </div>

                  <div className={styles.folderFooter}>
                    <span className={styles.muted}>
                      {folder.lastScan
                        ? translate('LastChecked', {
                            date: new Date(folder.lastScan).toLocaleString(),
                          })
                        : translate('WatchFolderNeverScanned')}
                    </span>
                    <div className={styles.folderActions}>
                      <SpinnerButton
                        kind={kinds.DEFAULT}
                        isSpinning={pendingId === folder.id}
                        onPress={() => handleToggleEnabled(folder)}
                      >
                        {folder.enabled
                          ? translate('Disable')
                          : translate('Enable')}
                      </SpinnerButton>
                      <Button
                        onPress={() => {
                          saveMutation.reset();
                          setForm({
                            id: folder.id,
                            path: folder.path,
                            enabled: folder.enabled,
                            importMode: folder.importMode,
                            cleanUpFolders: folder.cleanUpFolders,
                            autoAddSites: folder.autoAddSites,
                            autoAddRootFolderPath:
                              folder.autoAddRootFolderPath ?? '',
                            autoAddQualityProfileId:
                              folder.autoAddQualityProfileId,
                            autoAddMonitor: folder.autoAddMonitor,
                            importMovies: folder.importMovies,
                            dryRun: folder.dryRun,
                            minimumConfidence: folder.minimumConfidence,
                          });
                        }}
                      >
                        <Icon name={icons.EDIT} />
                      </Button>
                      <SpinnerButton
                        kind={kinds.DANGER}
                        isSpinning={pendingId === folder.id}
                        onPress={() => handleDelete(folder.id)}
                      >
                        <Icon name={icons.DELETE} />
                      </SpinnerButton>
                    </div>
                  </div>
                </div>
              );
            })}
          </div>
        </section>

        <LearnedRules />

        <section className={styles.section}>
          <div className={styles.sectionHeader}>
            <h2 className={styles.sectionTitle}>{translate('Files')}</h2>
            <div className={styles.filters}>
              {FILTERS.map((f) => (
                <button
                  key={f}
                  type="button"
                  className={classNames(
                    styles.filter,
                    filter === f && styles.filterActive
                  )}
                  onClick={() => handleFilterPress(f)}
                >
                  {filterLabel(f)}
                </button>
              ))}
            </div>
          </div>

          {reasons.length ? (
            <div className={styles.reasons}>
              <div className={styles.reasonsTitle}>
                {translate('WatchFolderWhyNotImported')}
              </div>
              {reasons.map(([reason, count]) => (
                <button
                  key={reason}
                  type="button"
                  aria-pressed={activeReason === reason}
                  className={classNames(
                    styles.reason,
                    activeReason === reason && styles.reasonActive
                  )}
                  onClick={() =>
                    setReasonFilter(activeReason === reason ? null : reason)
                  }
                >
                  <span className={styles.reasonCount}>{count}</span>
                  <span>{translate(reason)}</span>
                </button>
              ))}
            </div>
          ) : null}

          {filter === 'inLibrary' && duplicateIds.length ? (
            <div className={styles.bulkActions}>
              <Button
                kind={kinds.DANGER}
                onPress={() => setDuplicatesToRemove(duplicateIds)}
              >
                <Icon name={icons.DELETE} />{' '}
                {translate('WatchFolderRemoveDuplicates', {
                  count: duplicateIds.length,
                })}
              </Button>
            </div>
          ) : null}

          {items.error ? (
            <Alert kind={kinds.DANGER}>{getErrorMessage(items.error)}</Alert>
          ) : null}

          {items.data && !filteredItems.length ? (
            <div className={styles.empty}>
              <Icon name={icons.CHECK_CIRCLE} size={28} />
              <div>{translate('WatchFolderNoFiles')}</div>
            </div>
          ) : null}

          {filteredItems.length ? (
            <div className={styles.list}>
              {filteredItems.map((item) => (
                <div key={item.id} className={styles.item}>
                  <span
                    className={classNames(
                      styles.dot,
                      styles[STATUS_STATE[item.status]]
                    )}
                  />
                  <div className={styles.itemMain}>
                    <div className={styles.itemPath} title={item.path}>
                      {item.relativePath}
                    </div>
                    <div className={styles.itemReason}>
                      <strong>{translate(STATUS_LABEL[item.status])}</strong>
                      {item.reason ? ` · ${translate(item.reason)}` : null}
                      <ConfidenceBadge value={item.confidence} />
                    </div>
                    <ItemDetail item={item} />
                    {item.status === 'needsReview' || findingId === item.id ? (
                      <ReviewPanel
                        itemId={item.id}
                        suggestedEpisodeId={item.episodeId}
                        onDone={refreshAll}
                      />
                    ) : null}
                    {item.matchedBy ? (
                      <div className={styles.itemDetail}>
                        {describeMatch(item.matchedBy)}
                        {item.seriesTitleSlug ? (
                          <>
                            {' · '}
                            <Link to={`/site/${item.seriesTitleSlug}`}>
                              {item.seriesTitle}
                            </Link>
                          </>
                        ) : null}
                      </div>
                    ) : null}
                  </div>
                  <div className={styles.itemSide}>
                    <div>{formatBytes(item.size)}</div>
                    <div className={styles.muted}>
                      {new Date(item.lastAttempt).toLocaleString()}
                    </div>
                    {item.attempts > 1 && item.status !== 'imported' ? (
                      <div className={styles.muted}>
                        {translate('WatchFolderAttempts', {
                          count: item.attempts,
                        })}
                      </div>
                    ) : null}
                    {item.status === 'noMatch' || item.status === 'rejected' ? (
                      <Button
                        className={styles.retryButton}
                        onPress={() =>
                          setFindingId(findingId === item.id ? null : item.id)
                        }
                      >
                        <Icon name={icons.SEARCH} />{' '}
                        {translate('WatchFolderFindScene')}
                      </Button>
                    ) : null}
                    {item.reason === SAME_VIDEO ? (
                      <Button
                        className={styles.retryButton}
                        kind={kinds.DANGER}
                        onPress={() => setDuplicatesToRemove([item.id])}
                      >
                        <Icon name={icons.DELETE} />{' '}
                        {translate('WatchFolderRemoveDuplicate')}
                      </Button>
                    ) : null}
                    {item.status === 'imported' ? null : (
                      <SpinnerButton
                        className={styles.retryButton}
                        kind={kinds.DEFAULT}
                        isSpinning={pendingId === item.id}
                        onPress={() => handleRetryItem(item.id)}
                      >
                        <Icon name={icons.REFRESH} /> {translate('Retry')}
                      </SpinnerButton>
                    )}
                  </div>
                </div>
              ))}
            </div>
          ) : null}
        </section>

        <ConfirmModal
          isOpen={duplicatesToRemove.length > 0}
          kind={kinds.DANGER}
          title={translate('WatchFolderRemoveDuplicate')}
          message={translate('WatchFolderRemoveDuplicatesMessage', {
            count: duplicatesToRemove.length,
          })}
          confirmLabel={translate('WatchFolderRemoveDuplicate')}
          isSpinning={isRemoving}
          onConfirm={handleRemoveDuplicates}
          onCancel={handleCancelRemove}
        />
      </PageContentBody>
    </PageContent>
  );
}

export default AutoImport;
