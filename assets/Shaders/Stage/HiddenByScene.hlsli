    if (sceneDistance > 0.0 && distance(input.Base.WorldPosition, CameraPositionWS.xyz) > sceneDistance)
    {
        discard;
    }
