import { useQueryClient } from '@tanstack/react-query';
import React, { useCallback, useMemo, useState } from 'react';
import { useDispatch, useSelector } from 'react-redux';
import * as commandNames from 'Commands/commandNames';
import CheckInput from 'Components/Form/CheckInput';
import SpinnerButton from 'Components/Link/SpinnerButton';
import ConfirmModal from 'Components/Modal/ConfirmModal';
import useApiQuery from 'Helpers/Hooks/useApiQuery';
import { kinds } from 'Helpers/Props';
import { executeCommand } from 'Store/Actions/commandActions';
import createCommandExecutingSelector from 'Store/Selectors/createCommandExecutingSelector';
import { CheckInputChanged } from 'typings/inputs';
import formatBytes from 'Utilities/Number/formatBytes';
import translate from 'Utilities/String/translate';
import styles from './PerformerSiteCleanup.css';

interface CleanupSite {
  seriesId: number;
  title: string;
  path: string;
  sceneCount: number;
  fileCount: number;
  size: number;
  performers: string[];
}

const CLEANUP_PATH = '/performer/cleanup';

interface PerformerSiteCleanupProps {
  onCleanedUp: () => void;
}

function PerformerSiteCleanup({ onCleanedUp }: PerformerSiteCleanupProps) {
  const dispatch = useDispatch();
  const queryClient = useQueryClient();
  const isCleaningUp = useSelector(
    createCommandExecutingSelector(commandNames.PERFORMER_SITE_CLEANUP)
  );

  const { data } = useApiQuery<CleanupSite[]>({ path: CLEANUP_PATH });

  // Everything is chosen until you take a site out
  const [skipped, setSkipped] = useState<number[]>([]);
  const [isConfirmOpen, setIsConfirmOpen] = useState(false);

  const sites = useMemo(() => data ?? [], [data]);
  const chosen = useMemo(
    () => sites.map((s) => s.seriesId).filter((id) => !skipped.includes(id)),
    [sites, skipped]
  );

  const handleChange = useCallback(({ name, value }: CheckInputChanged) => {
    const id = Number(name);

    setSkipped((previous) =>
      value ? previous.filter((s) => s !== id) : [...previous, id]
    );
  }, []);

  const handleCleanupPress = useCallback(() => {
    setIsConfirmOpen(true);
  }, []);

  const handleCancel = useCallback(() => {
    setIsConfirmOpen(false);
  }, []);

  const handleConfirm = useCallback(() => {
    setIsConfirmOpen(false);
    dispatch(
      executeCommand({
        name: commandNames.PERFORMER_SITE_CLEANUP,
        seriesIds: chosen,
        commandFinished: () => {
          queryClient.invalidateQueries({ queryKey: [CLEANUP_PATH] });
          onCleanedUp();
        },
      })
    );
  }, [chosen, dispatch, onCleanedUp, queryClient]);

  if (!sites.length) {
    return null;
  }

  return (
    <section className={styles.cleanup}>
      <div className={styles.header}>
        <h2 className={styles.title}>{translate('PerformerCleanupTitle')}</h2>

        <SpinnerButton
          kind={kinds.PRIMARY}
          isSpinning={isCleaningUp}
          isDisabled={!chosen.length || isCleaningUp}
          onPress={handleCleanupPress}
        >
          {translate('PerformerCleanupButton', { count: chosen.length })}
        </SpinnerButton>
      </div>

      <div className={styles.info}>{translate('PerformerCleanupInfo')}</div>

      <div className={styles.sites}>
        {sites.map((site) => (
          <div key={site.seriesId} className={styles.site} title={site.path}>
            <CheckInput
              containerClassName={styles.check}
              name={site.seriesId.toString()}
              value={!skipped.includes(site.seriesId)}
              onChange={handleChange}
            />

            <div>
              <div className={styles.name}>{site.title}</div>
              <div className={styles.meta}>
                {translate('PerformerCleanupSummary', {
                  sceneCount: site.sceneCount,
                  fileCount: site.fileCount,
                  size: formatBytes(site.size),
                  performers: site.performers.join(', '),
                })}
              </div>
            </div>
          </div>
        ))}
      </div>

      <ConfirmModal
        isOpen={isConfirmOpen}
        kind={kinds.PRIMARY}
        title={translate('PerformerCleanupTitle')}
        message={translate('PerformerCleanupConfirm', { count: chosen.length })}
        confirmLabel={translate('PerformerCleanupButton', {
          count: chosen.length,
        })}
        onConfirm={handleConfirm}
        onCancel={handleCancel}
      />
    </section>
  );
}

export default PerformerSiteCleanup;
