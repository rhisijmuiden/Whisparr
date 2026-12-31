import React, { forwardRef } from 'react';
import Icon from 'Components/Icon';
import { icons } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import styles from './MovieFilterButton.css';

interface MovieFilterButtonProps {
  activeCount: number;
  isOpen: boolean;
  onPress: () => void;
}

const MovieFilterButton = forwardRef<HTMLButtonElement, MovieFilterButtonProps>(
  ({ activeCount, isOpen, onPress }, ref) => (
    <button
      ref={ref}
      type="button"
      className={styles.button}
      aria-haspopup="dialog"
      aria-expanded={isOpen}
      aria-label={
        activeCount
          ? translate('MovieFilterButtonActive', { count: activeCount })
          : undefined
      }
      onClick={onPress}
    >
      <Icon className={styles.icon} name={icons.FILTER} size={13} />
      {translate('Filters')}
      {activeCount ? <span className={styles.count}>{activeCount}</span> : null}
    </button>
  )
);

MovieFilterButton.displayName = 'MovieFilterButton';

export default MovieFilterButton;
