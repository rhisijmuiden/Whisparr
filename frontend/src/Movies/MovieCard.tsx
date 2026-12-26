import classNames from 'classnames';
import React, { memo, useCallback } from 'react';
import Icon from 'Components/Icon';
import Link from 'Components/Link/Link';
import { icons } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import Movie from './Movie';
import MoviePoster from './MoviePoster';
import styles from './MovieCard.css';

interface MovieCardProps {
  movie: Movie;
  isSaving: boolean;
  onOpen: (id: number) => void;
  onToggleMonitored: (id: number, monitored: boolean) => void;
}

export function getFileStatus({ hasFile, qualityName }: Movie) {
  if (hasFile) {
    return qualityName || translate('MovieOnDisk');
  }

  return translate('Missing');
}

function MovieCard({
  movie,
  isSaving,
  onOpen,
  onToggleMonitored,
}: MovieCardProps) {
  const { id, title, year, studioTitle, images, monitored, hasFile } = movie;

  const handlePress = useCallback(() => {
    onOpen(id);
  }, [id, onOpen]);

  const handleMonitorPress = useCallback(() => {
    onToggleMonitored(id, !monitored);
  }, [id, monitored, onToggleMonitored]);

  const monitorIcon = monitored ? icons.MONITORED : icons.UNMONITORED;
  const monitorLabel = translate(
    monitored ? 'MovieStopMonitoring' : 'MovieStartMonitoring',
    { title }
  );

  return (
    <div className={styles.card}>
      <Link
        className={styles.main}
        data-movie-id={id}
        aria-haspopup="dialog"
        onPress={handlePress}
      >
        <MoviePoster className={styles.poster} title={title} images={images} />

        <span className={styles.statusArea}>
          <span className={styles.status}>
            <Icon
              className={hasFile ? styles.available : styles.missing}
              name={hasFile ? icons.CHECK_CIRCLE : icons.MISSING}
              size={11}
            />
            <span className={styles.statusText}>{getFileStatus(movie)}</span>
          </span>
        </span>

        <span className={styles.title} title={title}>
          {title}
        </span>

        <span className={styles.meta}>
          <span className={styles.studio}>{studioTitle}</span>
          {year ? <span className={styles.year}>{year}</span> : null}
        </span>
      </Link>

      <Link
        className={classNames(
          styles.monitor,
          !monitored && styles.notMonitored
        )}
        title={monitorLabel}
        aria-label={monitorLabel}
        isDisabled={isSaving}
        onPress={handleMonitorPress}
      >
        <Icon
          name={isSaving ? icons.SPINNER : monitorIcon}
          size={14}
          isSpinning={isSaving}
        />
      </Link>
    </div>
  );
}

export default memo(MovieCard);
