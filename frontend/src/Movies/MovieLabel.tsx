import React from 'react';
import translate from 'Utilities/String/translate';
import styles from './MovieLabel.css';

interface MovieLabelProps {
  itemType?: string;
}

/**
 * Marks a complete movie in lists that otherwise hold scenes.
 */
function MovieLabel({ itemType }: MovieLabelProps) {
  if (itemType !== 'movie') {
    return null;
  }

  return <span className={styles.label}>{translate('Movie')}</span>;
}

export default MovieLabel;
