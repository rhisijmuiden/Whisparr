import { createSelector } from 'reselect';
import AppState from 'App/State/AppState';
import Series from 'Series/Series';

export function isSite(series: Series) {
  return !series.moviesOnly;
}

// The series without the studios that are only there for their movies, those are on the movies page
function createAllSitesSelector() {
  return createSelector(
    (state: AppState) => state.series.items,
    (items) => items.filter(isSite)
  );
}

export default createAllSitesSelector;
