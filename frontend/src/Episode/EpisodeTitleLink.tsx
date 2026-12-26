import React, { useCallback, useState } from 'react';
import Link from 'Components/Link/Link';
import EpisodeDetailsModal from 'Episode/EpisodeDetailsModal';
import { EpisodeEntity } from 'Episode/useEpisode';
import MovieLabel from 'Movies/MovieLabel';
import FinaleType from './FinaleType';
import styles from './EpisodeTitleLink.css';

interface EpisodeTitleLinkProps {
  episodeId: number;
  seriesId: number;
  episodeEntity: EpisodeEntity;
  episodeTitle: string;
  itemType?: string;
  finaleType?: string;
  showOpenSeriesButton: boolean;
}

function EpisodeTitleLink(props: EpisodeTitleLinkProps) {
  const { episodeTitle, itemType, finaleType, ...otherProps } = props;
  const [isDetailsModalOpen, setIsDetailsModalOpen] = useState(false);
  const handleLinkPress = useCallback(() => {
    setIsDetailsModalOpen(true);
  }, [setIsDetailsModalOpen]);
  const handleModalClose = useCallback(() => {
    setIsDetailsModalOpen(false);
  }, [setIsDetailsModalOpen]);

  return (
    <div className={styles.container}>
      <Link className={styles.link} onPress={handleLinkPress}>
        {episodeTitle}
      </Link>

      <MovieLabel itemType={itemType} />

      {finaleType ? <FinaleType finaleType={finaleType} /> : null}

      <EpisodeDetailsModal
        isOpen={isDetailsModalOpen}
        episodeTitle={episodeTitle}
        {...otherProps}
        onModalClose={handleModalClose}
      />
    </div>
  );
}

export default EpisodeTitleLink;
