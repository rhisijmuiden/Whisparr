import { useQueryClient } from '@tanstack/react-query';
import React, { useCallback, useState } from 'react';
import Icon from 'Components/Icon';
import Link from 'Components/Link/Link';
import SpinnerButton from 'Components/Link/SpinnerButton';
import useApiQuery from 'Helpers/Hooks/useApiQuery';
import { icons, kinds } from 'Helpers/Props';
import getQueryPath from 'Utilities/Fetch/getQueryPath';
import translate from 'Utilities/String/translate';
import pageStyles from './AutoImport.css';
import styles from './ReviewPanel.css';

interface Rule {
  id: number;
  watchFolderId: number;
  folderPath: string;
  seriesId: number;
  seriesTitle?: string;
  seriesTitleSlug?: string;
  created: string;
}

export const RULES_PATH = '/watchfolder/rules';

function LearnedRules() {
  const queryClient = useQueryClient();
  const rules = useApiQuery<Rule[]>({ path: RULES_PATH });
  const [pendingId, setPendingId] = useState<number | null>(null);

  const handleDelete = useCallback(
    async (id: number) => {
      setPendingId(id);

      try {
        await fetch(getQueryPath(`${RULES_PATH}/${id}`), {
          method: 'DELETE',
          headers: {
            'X-Api-Key': window.Whisparr.apiKey,
            'X-Whisparr-Client': 'Whisparr',
          },
        });
      } finally {
        setPendingId(null);
        queryClient.invalidateQueries({ queryKey: [RULES_PATH] });
      }
    },
    [queryClient]
  );

  if (!rules.data?.length) {
    return null;
  }

  return (
    <section className={pageStyles.section}>
      <h2 className={pageStyles.sectionTitle}>
        {translate('WatchFolderLearnedRules')}
      </h2>
      <p className={pageStyles.muted}>
        {translate('WatchFolderLearnedRulesHelpText')}
      </p>
      <div className={styles.rules}>
        {rules.data.map((rule) => (
          <div key={rule.id} className={styles.rule}>
            <Icon name={icons.FOLDER} />
            <div className={styles.rulePath} title={rule.folderPath}>
              {rule.folderPath}
            </div>
            <Icon name={icons.ARROW_RIGHT} />
            <Link to={`/site/${rule.seriesTitleSlug}`}>
              {rule.seriesTitle ?? rule.seriesId}
            </Link>
            <SpinnerButton
              kind={kinds.DANGER}
              isSpinning={pendingId === rule.id}
              title={translate('WatchFolderForgetRule')}
              onPress={() => handleDelete(rule.id)}
            >
              <Icon name={icons.DELETE} />
            </SpinnerButton>
          </div>
        ))}
      </div>
    </section>
  );
}

export default LearnedRules;
