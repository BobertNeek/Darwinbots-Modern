use crate::{BackendPreference, Engine, EngineError};

pub struct SaveFile;

impl SaveFile {
    const MAGIC: &'static [u8; 4] = b"DB3S";
    const VERSION: u16 = 4;

    pub fn encode(engine: &Engine) -> Result<Vec<u8>, EngineError> {
        let payload = serde_json::to_vec(&engine.db3s_v3_payload()?)?;
        Ok(Self::frame_payload(payload))
    }

    pub(crate) fn encode_without_restart_mode(engine: &Engine) -> Result<Vec<u8>, EngineError> {
        let mut value = engine.db3s_v3_payload()?;
        let object = value.as_object_mut().ok_or_else(|| {
            EngineError::Invariant("serialized engine must be an object".to_owned())
        })?;
        // A normal last-exit save preserves SimOpts.F1 but carries no external restart marker.
        object.insert(
            "native_f1".into(),
            serde_json::json!(engine.snapshot().native_f1_enabled),
        );
        object.insert(
            "local_mode".into(),
            serde_json::to_value(crate::modes::LocalModeState::default())?,
        );
        Ok(Self::frame_payload(serde_json::to_vec(&value)?))
    }

    pub fn encode_without_mutations(engine: &Engine) -> Result<Vec<u8>, EngineError> {
        let mut value = engine.db3s_v3_payload()?;
        let object = value.as_object_mut().ok_or_else(|| {
            EngineError::Invariant("serialized engine must be an object".to_owned())
        })?;
        object.insert(
            "mutations_enabled".to_owned(),
            serde_json::Value::Bool(false),
        );
        object.insert(
            "global_mutation_multiplier".to_owned(),
            serde_json::json!(0.0),
        );
        let species = object
            .get_mut("species")
            .and_then(serde_json::Value::as_array_mut)
            .ok_or_else(|| {
                EngineError::Invariant("serialized engine species must be an array".to_owned())
            })?;
        for definition in species {
            let definition = definition.as_object_mut().ok_or_else(|| {
                EngineError::Invariant("serialized species must be an object".to_owned())
            })?;
            definition.insert("mutation_rate".to_owned(), serde_json::json!(0.0));
        }
        let slots = object
            .get_mut("slots")
            .and_then(serde_json::Value::as_array_mut)
            .ok_or_else(|| {
                EngineError::Invariant("serialized engine slots must be an array".to_owned())
            })?;
        for slot in slots {
            let slot = slot.as_object_mut().ok_or_else(|| {
                EngineError::Invariant("serialized engine slot must be an object".to_owned())
            })?;
            let Some(organism) = slot
                .get_mut("organism")
                .and_then(serde_json::Value::as_object_mut)
            else {
                continue;
            };
            let flags = organism
                .get_mut("flags")
                .and_then(serde_json::Value::as_object_mut)
                .ok_or_else(|| {
                    EngineError::Invariant("serialized organism flags must be an object".to_owned())
                })?;
            flags.insert("can_mutate".to_owned(), serde_json::Value::Bool(false));
        }

        Ok(Self::frame_payload(serde_json::to_vec(&value)?))
    }

    fn frame_payload(payload: Vec<u8>) -> Vec<u8> {
        let mut bytes = Vec::with_capacity(10 + payload.len());
        bytes.extend_from_slice(Self::MAGIC);
        bytes.extend_from_slice(&Self::VERSION.to_le_bytes());
        bytes.extend_from_slice(&(payload.len() as u32).to_le_bytes());
        bytes.extend_from_slice(&payload);
        bytes
    }

    pub fn decode(bytes: &[u8]) -> Result<Engine, EngineError> {
        Self::decode_with_native_seed(bytes, 0)
    }

    /// Restore a modern checkpoint using the requested backend, without CPU fallback.
    pub fn decode_db3s_with_backend(
        bytes: &[u8],
        backend: BackendPreference,
    ) -> Result<Engine, EngineError> {
        Self::decode_db3s(bytes, Some(backend))
    }

    pub(crate) fn decode_with_native_seed(
        bytes: &[u8],
        native_seed: i32,
    ) -> Result<Engine, EngineError> {
        if !bytes.starts_with(Self::MAGIC) && bytes.len() >= 2 {
            let count = i16::from_le_bytes([bytes[0], bytes[1]]);
            if (0..=crate::MAX_ROBOTS as i16).contains(&count)
                && bytes.len() >= 2 + count as usize * 9_321
            {
                return Engine::from_native_sim_with_seed(bytes, native_seed);
            }
        }
        Self::decode_db3s(bytes, None)
    }

    fn decode_db3s(
        bytes: &[u8],
        backend: Option<BackendPreference>,
    ) -> Result<Engine, EngineError> {
        if bytes.len() < 10 || &bytes[..4] != Self::MAGIC {
            return Err(EngineError::InvalidSave("missing DB3S header".to_owned()));
        }
        let version = u16::from_le_bytes([bytes[4], bytes[5]]);
        let length = u32::from_le_bytes([bytes[6], bytes[7], bytes[8], bytes[9]]) as usize;
        if bytes.len() != 10 + length {
            return Err(EngineError::InvalidSave(
                "payload length does not match header".to_owned(),
            ));
        }
        let mut engine = match version {
            2 => Engine::from_db3s_v2_payload(serde_json::from_slice(&bytes[10..])?)?,
            3 | Self::VERSION => {
                Engine::from_db3s_v3_payload(serde_json::from_slice(&bytes[10..])?)?
            }
            _ => {
                return Err(EngineError::InvalidSave(format!(
                    "unsupported version {version}"
                )));
            }
        };
        if let Some(backend) = backend {
            engine.set_checkpoint_backend(backend);
        }
        Engine::restore(engine)
    }
}
