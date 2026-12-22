import classNames from 'classnames';
import React, { useCallback, useEffect, useState } from 'react';
import Alert from 'Components/Alert';
import Icon from 'Components/Icon';
import SpinnerButton from 'Components/Link/SpinnerButton';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import { icons, kinds } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import requestApi, { apiHeaders } from './requestApi';
import styles from './ReviewPanel.css';

interface Candidate {
  episodeId: number;
  seriesId: number;
  seriesTitle?: string;
  title: string;
  airDate?: string;
  runtime: number;
  performers: string[];
  hasFile: boolean;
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
  const [term, setTerm] = useState('');
  const [found, setFound] = useState<Candidate[] | null>(null);
  const [remember, setRemember] = useState(true);
  const [isSaving, setIsSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;

    requestApi<Candidate[]>(`/watchfolder/items/${itemId}/candidates`)
      .then((data) => {
        if (!cancelled) {
          setCandidates(data ?? []);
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

  useEffect(() => {
    const query = term.trim();

    if (query.length < 2) {
      setFound(null);
      return undefined;
    }

    let cancelled = false;

    const timeout = window.setTimeout(() => {
      requestApi<Candidate[]>(
        `/watchfolder/items/${itemId}/scenes?term=${encodeURIComponent(query)}`
      )
        .then((data) => {
          if (!cancelled) {
            setError(null);
            setFound(data ?? []);
          }
        })
        .catch((e: Error) => {
          if (!cancelled) {
            setError(e.message);
          }
        });
    }, 300);

    return () => {
      cancelled = true;
      window.clearTimeout(timeout);
    };
  }, [itemId, term]);

  const shown = found ?? candidates;

  // A scene that is no longer listed must not be imported by accident
  const isSelectedShown = !!shown?.some((c) => c.episodeId === selected);

  const handleApprove = useCallback(async () => {
    setIsSaving(true);
    setError(null);

    try {
      await requestApi(`/watchfolder/items/${itemId}/approve`, {
        method: 'POST',
        headers: apiHeaders(true),
        body: JSON.stringify({ episodeId: selected, remember }),
      });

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

      <input
        className={styles.search}
        type="search"
        value={term}
        placeholder={translate('WatchFolderSearchScenes')}
        aria-label={translate('WatchFolderSearchScenes')}
        onChange={(e) => setTerm(e.target.value)}
      />

      {shown?.length ? (
        <div className={styles.candidates} role="radiogroup">
          {shown.map((c) => (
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
                  {[
                    c.seriesTitle,
                    c.airDate,
                    c.performers.join(', '),
                    c.runtime ? `${c.runtime} min` : null,
                  ]
                    .filter(Boolean)
                    .join(' · ')}
                  {c.hasFile ? ` · ${translate('WatchFolderHasFile')}` : null}
                </div>
              </div>
            </label>
          ))}
        </div>
      ) : null}

      {found && !found.length && !error ? (
        <div className={styles.candidateMeta}>
          {translate('WatchFolderSearchNoResults')}
        </div>
      ) : null}

      {error ? <Alert kind={kinds.DANGER}>{error}</Alert> : null}

      <div className={styles.actions}>
        <SpinnerButton
          kind={kinds.PRIMARY}
          isSpinning={isSaving}
          isDisabled={!isSelectedShown}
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
