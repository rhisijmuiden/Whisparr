import React, { useEffect, useMemo } from 'react';
import { useDispatch } from 'react-redux';
import Button from 'Components/Link/Button';
import Modal from 'Components/Modal/Modal';
import ModalBody from 'Components/Modal/ModalBody';
import ModalContent from 'Components/Modal/ModalContent';
import ModalFooter from 'Components/Modal/ModalFooter';
import ModalHeader from 'Components/Modal/ModalHeader';
import { scrollDirections, sizes } from 'Helpers/Props';
import InteractiveSearch from 'InteractiveSearch/InteractiveSearch';
import {
  cancelFetchReleases,
  clearReleases,
} from 'Store/Actions/releaseActions';
import translate from 'Utilities/String/translate';

interface MovieInteractiveSearchModalProps {
  isOpen: boolean;
  movieId: number;
  studioId: number;
  title: string;
  onModalClose: () => void;
}

function MovieInteractiveSearchModal({
  isOpen,
  movieId,
  studioId,
  title,
  onModalClose,
}: MovieInteractiveSearchModalProps) {
  const dispatch = useDispatch();

  // Must keep a stable identity: InteractiveSearch refetches whenever this
  // changes, so a fresh object each render loops the search forever.
  const searchPayload = useMemo(
    () => ({ episodeId: movieId, seriesId: studioId }),
    [movieId, studioId]
  );

  // The releases are shared with every other search, don't leave ours behind
  useEffect(() => {
    if (!isOpen) {
      return;
    }

    return () => {
      dispatch(cancelFetchReleases());
      dispatch(clearReleases());
    };
  }, [isOpen, dispatch]);

  return (
    <Modal
      isOpen={isOpen}
      size={sizes.EXTRA_EXTRA_LARGE}
      closeOnBackgroundClick={false}
      onModalClose={onModalClose}
    >
      <ModalContent onModalClose={onModalClose}>
        <ModalHeader>
          {translate('MovieInteractiveSearchHeader', { title })}
        </ModalHeader>

        <ModalBody scrollDirection={scrollDirections.BOTH}>
          <InteractiveSearch type="episode" searchPayload={searchPayload} />
        </ModalBody>

        <ModalFooter>
          <Button onPress={onModalClose}>{translate('Close')}</Button>
        </ModalFooter>
      </ModalContent>
    </Modal>
  );
}

export default MovieInteractiveSearchModal;
