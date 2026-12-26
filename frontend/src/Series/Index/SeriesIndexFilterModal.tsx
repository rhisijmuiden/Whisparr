import React, { useCallback } from 'react';
import { useDispatch, useSelector } from 'react-redux';
import { createSelector } from 'reselect';
import AppState from 'App/State/AppState';
import FilterModal, { FilterModalProps } from 'Components/Filter/FilterModal';
import Series from 'Series/Series';
import { setSeriesFilter } from 'Store/Actions/seriesIndexActions';
import createAllSitesSelector from 'Store/Selectors/createAllSitesSelector';

function createFilterBuilderPropsSelector() {
  return createSelector(
    (state: AppState) => state.seriesIndex.filterBuilderProps,
    (filterBuilderProps) => {
      return filterBuilderProps;
    }
  );
}

type SeriesIndexFilterModalProps = FilterModalProps<Series>;

export default function SeriesIndexFilterModal(
  props: SeriesIndexFilterModalProps
) {
  const sectionItems = useSelector(createAllSitesSelector());
  const filterBuilderProps = useSelector(createFilterBuilderPropsSelector());

  const dispatch = useDispatch();

  const dispatchSetFilter = useCallback(
    (payload: unknown) => {
      dispatch(setSeriesFilter(payload));
    },
    [dispatch]
  );

  return (
    <FilterModal
      {...props}
      sectionItems={sectionItems}
      filterBuilderProps={filterBuilderProps}
      customFilterType="series"
      dispatchSetFilter={dispatchSetFilter}
    />
  );
}
