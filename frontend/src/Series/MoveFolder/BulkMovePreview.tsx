import React, { useEffect } from 'react';
import Alert from 'Components/Alert';
import Icon from 'Components/Icon';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import useApiMutation from 'Helpers/Hooks/useApiMutation';
import { icons, kinds } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import {
  problemText,
  SiteFolderMovePreview,
} from './MoveSiteFolderModalContent';
import styles from './BulkMovePreview.css';

interface BulkMovePreviewProps {
  seriesIds: number[];
  rootFolderPath: string;
}

function BulkMovePreview({ seriesIds, rootFolderPath }: BulkMovePreviewProps) {
  const { mutate, data, isPending, error } = useApiMutation<
    SiteFolderMovePreview[],
    { seriesIds: number[]; rootFolderPath: string }
  >({
    path: '/series/move/bulk-preview',
    method: 'POST',
  });

  useEffect(() => {
    mutate({ seriesIds, rootFolderPath });
  }, [seriesIds, rootFolderPath, mutate]);

  if (isPending) {
    return <LoadingIndicator />;
  }

  if (error || !data) {
    return (
      <Alert kind={kinds.DANGER}>
        {translate('MoveSiteFolderPreviewError')}
      </Alert>
    );
  }

  const movable = data.filter((p) => p.canMove).length;
  const skipped = data.length - movable;

  return (
    <div className={styles.preview}>
      <Alert kind={skipped ? kinds.WARNING : kinds.INFO}>
        {translate('BulkMoveSummary', {
          movable,
          total: data.length,
          skipped,
        })}
      </Alert>

      <div className={styles.list}>
        {data.map((p) => (
          <div key={p.seriesId} className={styles.row}>
            <Icon
              className={p.canMove ? styles.ok : styles.blocked}
              name={p.canMove ? icons.CHECK : icons.DANGER}
            />

            <div className={styles.details}>
              <div className={styles.title}>{p.title}</div>
              <div className={styles.path}>{p.sourcePath}</div>
              {p.destinationPath ? (
                <div className={styles.path}>&rarr; {p.destinationPath}</div>
              ) : null}
              {p.problems.map((code) => (
                <div key={code} className={styles.problem}>
                  {problemText(code)}
                </div>
              ))}
            </div>
          </div>
        ))}
      </div>
    </div>
  );
}

export default BulkMovePreview;
