import classNames from 'classnames';
import React, { useCallback, useEffect, useState } from 'react';
import Alert from 'Components/Alert';
import Icon from 'Components/Icon';
import SpinnerButton from 'Components/Link/SpinnerButton';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import { icons, kinds } from 'Helpers/Props';
import getQueryPath from 'Utilities/Fetch/getQueryPath';
import translate from 'Utilities/String/translate';
import styles from './ReviewPanel.css';

interface Candidate {
  episodeId: number;
  seriesId: number;
  seriesTitle?: string;
  title: string;
  airDate?: string;
  performers: string[];
  hasFile: boolean;
}

function headers(json = false): HeadersInit {
  return {
    ...(json ? { 'Content-Type': 'application/json' } : {}),
    'X-Api-Key': window.Whisparr.apiKey,
    'X-Whisparr-Client': 'Whisparr',
  };
}

export function ConfidenceBadge({ value }: { value?: number }) {
  if (value == null) {
    return null;
  }

  let level: 'high' | 'medium' | 'low' = 'low';

  if (value >= 90) {
    level = 'high';
  } else if (value >= 75) {
    level = 'medium';
  }

  return (
    <span
      className={classNames(styles.confidence, styles[level])}
      title={translate('WatchFolderConfidence')}
    >
      {value}%
    </span>
  );
}

interface ReviewPanelProps {
  itemId: number;
  suggestedEpisodeId?: number;
  onDone: () => void;
}

function ReviewPanel({ itemId, suggestedEpisodeId, onDone }: ReviewPanelProps) {
  const [candidates, setCandidates] = useState<Candidate[] | null>(null);
  const [selected, setSelected] = useState<number | undefined>(
    suggestedEpisodeId
  );
  const [remember, setRemember] = useState(true);
  const [isSaving, setIsSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;

    fetch(getQueryPath(`/watchfolder/items/${itemId}/candidates`), {
      headers: headers(),
    })
      .then((r) => (r.ok ? r.json() : Promise.reject(new Error(r.statusText))))
      .then((data: Candidate[]) => {
        if (!cancelled) {
          setCandidates(data);
          setSelected((current) => current ?? data[0]?.episodeId);
        }
      })
      .catch((e: Error) => {
        if (!cancelled) {
          setError(e.message);
          setCandidates([]);
        }
      });

    return () => {
      cancelled = true;
    };
  }, [itemId]);

  const handleApprove = useCallback(async () => {
    setIsSaving(true);
    setError(null);

    try {
      const response = await fetch(
        getQueryPath(`/watchfolder/items/${itemId}/approve`),
        {
          method: 'POST',
          headers: headers(true),
          body: JSON.stringify({ episodeId: selected, remember }),
        }
      );

      if (!response.ok) {
        const body = await response.json().catch(() => null);
        throw new Error(body?.message ?? response.statusText);
      }

      onDone();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setIsSaving(false);
    }
  }, [itemId, selected, remember, onDone]);

  return (
    <div className={styles.panel}>
      <div className={styles.title}>{translate('WatchFolderPickScene')}</div>

      {candidates === null ? <LoadingIndicator size={20} /> : null}

      {candidates?.length ? (
        <div className={styles.candidates} role="radiogroup">
          {candidates.map((c) => (
            <label
              key={c.episodeId}
              className={classNames(
                styles.candidate,
                selected === c.episodeId && styles.selected
              )}
            >
              <input
                className={styles.radio}
                type="radio"
                name={`candidate-${itemId}`}
                checked={selected === c.episodeId}
                onChange={() => setSelected(c.episodeId)}
              />
              <div className={styles.candidateText}>
                <div className={styles.candidateTitle}>{c.title}</div>
                <div className={styles.candidateMeta}>
                  {[c.seriesTitle, c.airDate, c.performers.join(', ')]
                    .filter(Boolean)
                    .join(' · ')}
                  {c.hasFile ? ` · ${translate('WatchFolderHasFile')}` : null}
                </div>
              </div>
            </label>
          ))}
        </div>
      ) : null}

      {candidates && !candidates.length && !error ? (
        <div className={styles.candidateMeta}>
          {translate('WatchFolderNoCandidates')}
        </div>
      ) : null}

      {error ? <Alert kind={kinds.DANGER}>{error}</Alert> : null}

      <div className={styles.actions}>
        <SpinnerButton
          kind={kinds.PRIMARY}
          isSpinning={isSaving}
          isDisabled={!selected}
          onPress={handleApprove}
        >
          <Icon name={icons.CHECK} /> {translate('WatchFolderImportThis')}
        </SpinnerButton>
        <label className={styles.remember}>
          <input
            type="checkbox"
            checked={remember}
            onChange={(e) => setRemember(e.target.checked)}
          />
          {translate('WatchFolderRememberFolder')}
        </label>
      </div>
    </div>
  );
}

export default ReviewPanel;
