import { useQueryClient } from '@tanstack/react-query';
import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { useDispatch, useSelector } from 'react-redux';
import * as commandNames from 'Commands/commandNames';
import Alert from 'Components/Alert';
import Icon from 'Components/Icon';
import Label from 'Components/Label';
import Button from 'Components/Link/Button';
import Link from 'Components/Link/Link';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import ConfirmModal from 'Components/Modal/ConfirmModal';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import PageToolbar from 'Components/Page/Toolbar/PageToolbar';
import PageToolbarButton from 'Components/Page/Toolbar/PageToolbarButton';
import PageToolbarSection from 'Components/Page/Toolbar/PageToolbarSection';
import useApiQuery from 'Helpers/Hooks/useApiQuery';
import usePrevious from 'Helpers/Hooks/usePrevious';
import { icons, kinds } from 'Helpers/Props';
import { executeCommand } from 'Store/Actions/commandActions';
import createCommandExecutingSelector from 'Store/Selectors/createCommandExecutingSelector';
import formatBytes from 'Utilities/Number/formatBytes';
import getErrorMessage from 'Utilities/Object/getErrorMessage';
import translate from 'Utilities/String/translate';
import styles from './Duplicates.css';

interface DuplicateEpisode {
  id: number;
  title: string;
  airDate?: string;
}

interface DuplicateFile {
  id: number;
  seriesId: number;
  seriesTitle?: string;
  titleSlug?: string;
  relativePath: string;
  path: string;
  size: number;
  dateAdded: string;
  quality?: string;
  episodes: DuplicateEpisode[];
}

interface DuplicateGroup {
  osHash: string;
  size: number;
  files: DuplicateFile[];
}

const PATH = '/duplicate';

function Duplicates() {
  const dispatch = useDispatch();
  const queryClient = useQueryClient();
  const [fileToDelete, setFileToDelete] = useState<DuplicateFile | null>(null);
  const [isDeleting, setIsDeleting] = useState(false);
  const [deleteError, setDeleteError] = useState<string | null>(null);

  const isHashing = useSelector(
    createCommandExecutingSelector(commandNames.COMPUTE_VIDEO_HASHES)
  );
  const wasHashing = usePrevious(isHashing);

  const { data, isFetching, error } = useApiQuery<DuplicateGroup[]>({
    path: PATH,
  });

  useEffect(() => {
    if (wasHashing && !isHashing) {
      queryClient.invalidateQueries({ queryKey: [PATH] });
    }
  }, [wasHashing, isHashing, queryClient]);

  const groups = useMemo(() => data ?? [], [data]);

  const wasted = useMemo(
    () => groups.reduce((acc, g) => acc + g.size * (g.files.length - 1), 0),
    [groups]
  );

  const handleScanPress = useCallback(() => {
    dispatch(executeCommand({ name: commandNames.COMPUTE_VIDEO_HASHES }));
  }, [dispatch]);

  const handleConfirmDelete = useCallback(async () => {
    if (!fileToDelete) {
      return;
    }

    setIsDeleting(true);
    setDeleteError(null);

    try {
      const response = await fetch(
        `${window.Whisparr.urlBase}/api/v3/episodefile/${fileToDelete.id}`,
        {
          method: 'DELETE',
          headers: {
            'X-Api-Key': window.Whisparr.apiKey,
            'X-Whisparr-Client': 'Whisparr',
          },
        }
      );

      if (!response.ok) {
        setDeleteError(response.statusText || String(response.status));
      }
    } finally {
      setIsDeleting(false);
      setFileToDelete(null);
      queryClient.invalidateQueries({ queryKey: [PATH] });
    }
  }, [fileToDelete, queryClient]);

  const handleCancelDelete = useCallback(() => {
    setFileToDelete(null);
  }, []);

  return (
    <PageContent title={translate('Duplicates')}>
      <PageToolbar>
        <PageToolbarSection>
          <PageToolbarButton
            label={translate('ScanForDuplicates')}
            iconName={icons.REFRESH}
            isSpinning={isHashing}
            onPress={handleScanPress}
          />
        </PageToolbarSection>
      </PageToolbar>

      <PageContentBody>
        <Alert kind={kinds.INFO}>
          {translate('DuplicatesInfo')}{' '}
          <Link to="/settings/metadatasource">
            {translate('MetadataSourceSettings')}
          </Link>
        </Alert>

        <div className={styles.summary}>
          <div className={styles.stat}>
            <div className={styles.statValue}>{groups.length}</div>
            <div className={styles.statLabel}>
              {translate('DuplicateGroups')}
            </div>
          </div>

          <div className={styles.stat}>
            <div className={styles.statValue}>
              {groups.reduce((acc, g) => acc + g.files.length, 0)}
            </div>
            <div className={styles.statLabel}>
              {translate('DuplicateFiles')}
            </div>
          </div>

          <div className={styles.stat}>
            <div className={styles.statValue}>{formatBytes(wasted)}</div>
            <div className={styles.statLabel}>
              {translate('DuplicateWastedSpace')}
            </div>
          </div>
        </div>

        {isFetching && !data ? <LoadingIndicator /> : null}

        {error ? (
          <Alert kind={kinds.DANGER}>{getErrorMessage(error)}</Alert>
        ) : null}

        {deleteError ? <Alert kind={kinds.DANGER}>{deleteError}</Alert> : null}

        {data && !groups.length ? (
          <div className={styles.message}>
            <Icon name={icons.CHECK_CIRCLE} size={28} />
            <div>{translate('NoDuplicatesFound')}</div>
          </div>
        ) : null}

        {groups.map((group) => (
          <div key={group.osHash} className={styles.group}>
            <div className={styles.groupHeader}>
              <span>
                {translate('DuplicateGroupTitle', {
                  count: group.files.length,
                  size: formatBytes(group.size),
                })}
              </span>
              <span className={styles.hash}>oshash {group.osHash}</span>
            </div>

            {group.files.map((file, index) => (
              <div key={file.id} className={styles.file}>
                <div className={styles.fileInfo}>
                  <div className={styles.site}>
                    {file.titleSlug ? (
                      <Link to={`/site/${file.titleSlug}`}>
                        {file.seriesTitle}
                      </Link>
                    ) : (
                      file.seriesTitle
                    )}
                  </div>
                  <div className={styles.scene}>
                    {file.episodes
                      .map((e) =>
                        e.airDate ? `${e.title} (${e.airDate})` : e.title
                      )
                      .join(', ')}
                  </div>
                  <div className={styles.path} title={file.path}>
                    {file.path}
                  </div>
                </div>

                <div className={styles.fileActions}>
                  {index === 0 ? (
                    <Label kind={kinds.SUCCESS}>{translate('Oldest')}</Label>
                  ) : null}
                  {file.quality ? <Label>{file.quality}</Label> : null}
                  <Button
                    kind={kinds.DANGER}
                    onPress={() => setFileToDelete(file)}
                  >
                    <Icon name={icons.DELETE} /> {translate('Delete')}
                  </Button>
                </div>
              </div>
            ))}
          </div>
        ))}

        <ConfirmModal
          isOpen={!!fileToDelete}
          kind={kinds.DANGER}
          title={translate('DeleteEpisodeFile')}
          message={translate('DeleteDuplicateFileMessage', {
            path: fileToDelete?.path ?? '',
          })}
          confirmLabel={translate('Delete')}
          isSpinning={isDeleting}
          onConfirm={handleConfirmDelete}
          onCancel={handleCancelDelete}
        />
      </PageContentBody>
    </PageContent>
  );
}

export default Duplicates;
