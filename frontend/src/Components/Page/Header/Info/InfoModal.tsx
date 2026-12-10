import React from 'react';
import Modal from 'Components/Modal/Modal';
import { sizes } from 'Helpers/Props';
import InfoModalContent from './InfoModalContent';

interface InfoModalProps {
  isOpen: boolean;
  onModalClose: () => void;
}

function InfoModal({ isOpen, onModalClose }: InfoModalProps) {
  return (
    <Modal isOpen={isOpen} size={sizes.MEDIUM} onModalClose={onModalClose}>
      <InfoModalContent onModalClose={onModalClose} />
    </Modal>
  );
}

export default InfoModal;
