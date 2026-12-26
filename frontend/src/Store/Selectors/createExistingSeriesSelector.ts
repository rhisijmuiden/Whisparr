import { createSelector } from 'reselect';
import createAllSitesSelector from './createAllSitesSelector';

function createExistingSeriesSelector(tvdbId: number | undefined) {
  return createSelector(createAllSitesSelector(), (series) => {
    if (tvdbId == null) {
      return false;
    }

    return series.some((s) => s.tvdbId === tvdbId);
  });
}

export default createExistingSeriesSelector;
