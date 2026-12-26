import React from 'react';
import Modal from 'Components/Modal/Modal';
import { sizes } from 'Helpers/Props';
import AddMovieModalContent, {
  AddMovieModalContentProps,
} from './AddMovieModalContent';

interface AddMovieModalProps extends AddMovieModalContentProps {
  isOpen: boolean;
}

function AddMovieModal({
  isOpen,
  onModalClose,
  ...otherProps
}: AddMovieModalProps) {
  return (
    <Modal isOpen={isOpen} size={sizes.MEDIUM} onModalClose={onModalClose}>
      <AddMovieModalContent {...otherProps} onModalClose={onModalClose} />
    </Modal>
  );
}

export default AddMovieModal;
