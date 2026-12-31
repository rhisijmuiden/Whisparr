import classNames from 'classnames';
import React, { memo } from 'react';
import Icon from 'Components/Icon';
import { icons } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import { FilterMode, FilterValue } from './movieFilter';
import styles from './MovieFilterValue.css';

interface MovieFilterValueProps {
  value: string;
  storedLabel: string;
  label: string;
  count: number;
  mode: FilterMode | null;
  onModeChange: (
    value: Pick<FilterValue, 'key' | 'label'>,
    mode: FilterMode | null
  ) => void;
}

function MovieFilterValue({
  value,
  storedLabel,
  label,
  count,
  mode,
  onModeChange,
}: MovieFilterValueProps) {
  const toggle = (next: FilterMode) => {
    onModeChange(
      { key: value, label: storedLabel },
      mode === next ? null : next
    );
  };

  const includeLabel = translate('MovieFilterIncludeValue', { value: label });
  const excludeLabel = translate('MovieFilterExcludeValue', { value: label });

  return (
    <li
      className={classNames(
        styles.value,
        mode === 'include' && styles.included,
        mode === 'exclude' && styles.excluded,
        !mode && !count && styles.none
      )}
    >
      <span className={styles.label} title={label}>
        {label}
      </span>
      <span className={styles.count}>{count.toLocaleString()}</span>

      <button
        type="button"
        className={classNames(styles.button, styles.include)}
        title={includeLabel}
        aria-label={includeLabel}
        aria-pressed={mode === 'include'}
        onClick={() => toggle('include')}
      >
        <Icon name={icons.CHECK} size={13} />
      </button>

      <button
        type="button"
        className={classNames(styles.button, styles.exclude)}
        title={excludeLabel}
        aria-label={excludeLabel}
        aria-pressed={mode === 'exclude'}
        onClick={() => toggle('exclude')}
      >
        <Icon name={icons.BLOCKLIST} size={13} />
      </button>
    </li>
  );
}

export default memo(MovieFilterValue);
