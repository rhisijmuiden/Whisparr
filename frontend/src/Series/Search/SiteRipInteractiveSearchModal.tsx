import React, { useCallback, useEffect, useMemo } from 'react';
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
import styles from './SeasonInteractiveSearchModalContent.css';

interface SiteRipInteractiveSearchModalProps {
  isOpen: boolean;
  seriesId: number;
  title: string;
  onModalClose(): void;
}

function SiteRipInteractiveSearchModal({
  isOpen,
  seriesId,
  title,
  onModalClose,
}: SiteRipInteractiveSearchModalProps) {
  const dispatch = useDispatch();

  // Stable identity, InteractiveSearch refetches whenever the payload changes.
  const searchPayload = useMemo(
    () => ({ seriesId, siteRip: true }),
    [seriesId]
  );

  const handleModalClose = useCallback(() => {
    dispatch(cancelFetchReleases());
    dispatch(clearReleases());

    onModalClose();
  }, [dispatch, onModalClose]);

  useEffect(() => {
    return () => {
      dispatch(cancelFetchReleases());
      dispatch(clearReleases());
    };
  }, [dispatch]);

  return (
    <Modal
      isOpen={isOpen}
      size={sizes.EXTRA_EXTRA_LARGE}
      closeOnBackgroundClick={false}
      onModalClose={handleModalClose}
    >
      <ModalContent onModalClose={handleModalClose}>
        <ModalHeader>
          {translate('SiteRipSearchModalHeader', { title })}
        </ModalHeader>

        <ModalBody scrollDirection={scrollDirections.BOTH}>
          {isOpen ? (
            <InteractiveSearch type="season" searchPayload={searchPayload} />
          ) : null}
        </ModalBody>

        <ModalFooter className={styles.modalFooter}>
          <div>{translate('SiteRipSearchHelpText')}</div>

          <Button onPress={handleModalClose}>{translate('Close')}</Button>
        </ModalFooter>
      </ModalContent>
    </Modal>
  );
}

export default SiteRipInteractiveSearchModal;
