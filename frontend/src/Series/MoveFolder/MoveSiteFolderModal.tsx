import React from 'react';
import Modal from 'Components/Modal/Modal';
import { sizes } from 'Helpers/Props';
import MoveSiteFolderModalContent, {
  MoveSiteFolderModalContentProps,
} from './MoveSiteFolderModalContent';

interface MoveSiteFolderModalProps extends MoveSiteFolderModalContentProps {
  isOpen: boolean;
}

function MoveSiteFolderModal({
  isOpen,
  onModalClose,
  ...otherProps
}: MoveSiteFolderModalProps) {
  return (
    <Modal isOpen={isOpen} size={sizes.LARGE} onModalClose={onModalClose}>
      <MoveSiteFolderModalContent {...otherProps} onModalClose={onModalClose} />
    </Modal>
  );
}

export default MoveSiteFolderModal;
